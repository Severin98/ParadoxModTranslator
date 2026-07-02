using ModTranslator.BO.Constants;
using ModTranslator.BO.Objects.API_DTO;
using ModTranslator.BO.Objects.Requests;
using ModTranslator.BO.Objects.Settings;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace ModTranslator.BLL.Services.TranslateFiles
{
    public class TranslateFilesService : ITranslateFilesService
    {
        private readonly AppSettings _appSettings;
        private readonly HttpClient _httpClient;
        private string LanguageCode = "";
        private string LanguageName = "";
        private bool HasErrors = false;

        public TranslateFilesService(
            HttpClient httpClient,
            AppSettings appSettings)
        {
            _httpClient = httpClient;
            _appSettings = appSettings;
        }

        /// <summary>
        /// Translates multiple localization files using an external API and writes the translations to output files.
        /// It manages concurrency, avoids re-translating existing lines, and handles errors during translation.
        /// </summary>
        /// <param name="request">The translation request containing file paths and language details.</param>
        /// <returns>A tuple indicating success and a message describing the outcome.</returns>
        public async Task<(bool isSuccess, string message)> TranslateFiles(TranslationRequest request)
        {
            HasErrors = false;

            if (_appSettings.APISettings.ApiKey == "Put your API key here and edit Url and Model to match yours.")
            {
                return (false, "Go into the appsettings.json file and input your API settings.");
            }

            foreach (string filePath in request.Files)
            {
                List<string>? fileLines = await GetFileContent(filePath);
                if (fileLines == null)
                {
                    return (false, ConstantStrings.ErrorNullUploadedFile);
                }

                if (!SetLanguageCode(fileLines[0]))
                {
                    return (false, ConstantStrings.InvalidLanguageValueInFirstLine);
                }

                string fileName = Path.GetFileName(filePath);
                string outputFilePath = await CreateTranslatedFileIfDontExist(request.CurrentPath, fileName, fileLines);

                if (File.Exists(outputFilePath))
                {
                    string[] existingLines = await File.ReadAllLinesAsync(outputFilePath);
                    HashSet<string> existingKeys = [];

                    foreach (string? line in existingLines.Skip(1))
                    {
                        string trimmedLine = line.Trim();
                        if (string.IsNullOrEmpty(trimmedLine) || trimmedLine.StartsWith('#'))
                        {
                            continue;
                        }

                        int colonIndex = trimmedLine.IndexOf(':');
                        if (colonIndex > 0)
                        {
                            string key = trimmedLine[..colonIndex].Trim();
                            _ = existingKeys.Add(key);
                        }
                    }

                    fileLines = [.. fileLines
                        .Where(line =>
                        {
                            string trimmedLine = line.Trim();
                            if (string.IsNullOrEmpty(trimmedLine) || trimmedLine.StartsWith('#')){
                                return true;
                            }
                            int colonIndex = trimmedLine.IndexOf(':');
                            if (colonIndex == -1 || colonIndex == 0) {
                                return true;
                            }
                            string key = trimmedLine[..colonIndex].Trim();
                            return !existingKeys.Contains(key);
                        })];
                }

                using SemaphoreSlim fileWriteLock = new(1, 1);
                Channel<List<string>> workChannel = Channel.CreateUnbounded<List<string>>();

                _ = Task.Run(async () =>
                {
                    List<string> batch = [];

                    foreach (string line in fileLines)
                    {
                        string trimmedLine = line.Trim();
                        if (trimmedLine.StartsWith(LanguageCode))
                        {
                            continue;
                        }

                        batch.Add(trimmedLine);

                        if (batch.Count >= _appSettings.RequestsSettings.MaxLengthOfRequests)
                        {
                            await workChannel.Writer.WriteAsync(batch);
                            batch = [];
                        }
                    }

                    if (batch.Count > 0)
                    {
                        await workChannel.Writer.WriteAsync(batch);
                    }

                    workChannel.Writer.Complete();
                });

                List<Task> workers = [];
                for (int i = 0; i < _appSettings.RequestsSettings.MaxConcurrentRequests; i++)
                {
                    workers.Add(Task.Run(async () =>
                    {
                        while (await workChannel.Reader.WaitToReadAsync())
                        {
                            while (workChannel.Reader.TryRead(out List<string>? batch))
                            {
                                string? translation = await GetTranslationFromAPI(batch);

                                if (translation == null)
                                {
                                    HasErrors = true;
                                    continue;
                                }

                                List<string> outputLines = ProcessTranslation(batch, translation);

                                await fileWriteLock.WaitAsync();
                                try
                                {
                                    await File.AppendAllTextAsync(outputFilePath, string.Join('\n', outputLines) + Environment.NewLine);
                                }
                                finally
                                {
                                    _ = fileWriteLock.Release();
                                }
                            }
                        }
                    }));
                }

                await Task.WhenAll(workers);
                await File.AppendAllTextAsync(outputFilePath, "#File translation finished" + Environment.NewLine);
            }

            string result = "Translation finished.";
            if (HasErrors)
            {
                result += "\nThere could be errors in the translation, please review the files.";
            }

            return (!HasErrors, result);
        }

        /// <summary>
        /// Sends a batch of lines to the translation API and returns the translated text.
        /// Handles API request setup, serialization, and error handling.
        /// </summary>
        /// <param name="lines">The lines to translate.</param>
        /// <returns>The translated text returned from the API or null if an error occurs.</returns>
        private async Task<string?> GetTranslationFromAPI(List<string> lines)
        {
            APIRequest.Data requestBody = new()
            {
                Model = _appSettings.APISettings.Model,
                Messages =
                [
                    new APIRequest.Message { Role = "system", Content = GenerateSystemPrompt() },
                    new APIRequest.Message { Role = "user", Content = string.Join('\n', lines) }
                ]
            };

            StringContent requestContent = new(JsonSerializer.Serialize(requestBody), Encoding.UTF8, "application/json");
            using HttpRequestMessage apiRequest = new(HttpMethod.Post, _appSettings.APISettings.Url)
            {
                Content = requestContent,
                Headers = { Authorization = new AuthenticationHeaderValue("Bearer", _appSettings.APISettings.ApiKey) }
            };

            try
            {
                using CancellationTokenSource cts = new(TimeSpan.FromSeconds(_appSettings.RequestsSettings.TimeoutSeconds));
                HttpResponseMessage response = await _httpClient.SendAsync(apiRequest, cts.Token);
                string responseString = await response.Content.ReadAsStringAsync();
                return JsonSerializer.Deserialize<APIResponse>(responseString)?.Choices?.FirstOrDefault()?.Message?.Content;
            }
            catch (Exception ex)
            {
                HasErrors = true;
                Console.WriteLine($"Error in API request: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Generates the system prompt message used to instruct the translation API about the task context.
        /// It includes language information and instructions to preserve placeholders.
        /// </summary>
        /// <returns>A string containing the system prompt for the translation API.</returns>
        private string GenerateSystemPrompt()
        {
            string language = LanguagesManager.GetLanguageKey(LanguageCode);

            return $"""
            You are a professional translator localizing Paradox game mods into {language}.

            Each input line has the format:  key: "text"

            Rules:
            1. Translate ONLY the text inside the double quotes into {language}. Never change the key.
            2. Return EXACTLY one line for each input line, in the same order. Do not add, merge,
               split, remove, or reorder lines. No explanations, notes, or code fences.
            3. Keep each line as  key: "translated text"  - same key, colon, and surrounding quotes.
            4. Copy these tokens verbatim, never translate them:
               - $variables$          (e.g. $value$)
               - £icons£              (e.g. £energy£)
               - [scripted.functions] (e.g. [From.GetName])
               - §X color codes and their §! terminators (e.g. §Y ... §!)
               - literal \n sequences and \" escaped quotes
            5. Only the human-readable words change; keep all punctuation and markup in place.

            Output nothing except the translated lines.
            """;
        }

        /// <summary>
        /// Processes the raw translated text returned from the API, pairing it with the original lines,
        /// and formats the output to maintain keys and translated values.
        /// Detects mismatches in line counts and flags errors if necessary.
        /// </summary>
        /// <param name="originalLines">The original lines sent for translation.</param>
        /// <param name="translation">The translated text returned from the API.</param>
        /// <returns>A list of formatted translated lines ready for output.</returns>
        private List<string> ProcessTranslation(List<string> originalLines, string translation)
        {
            List<string> result = [];

            string[] translatedLines = translation.Split('\n', StringSplitOptions.RemoveEmptyEntries);

            if (originalLines.Count != translatedLines.Length)
            {
                HasErrors = true;
                result = ["#Error: Mismatch in translated lines count. Review the following:",
                    .. translatedLines.Select(line => $"  {line}")];
            }
            else
            {
                try
                {
                result = [.. originalLines.Zip(translatedLines, (original, translated) =>
                    {
                        int colonIndex = original.IndexOf(':');
                        if (colonIndex == -1) { return original; } string key = original[..colonIndex].Trim();
                        string value = translated.Split(':', 2)[1].Trim();
                        return $"  {key}: {value}";
                    })
                ];
            }
                catch (Exception)
                {
                    HasErrors = true;
                    result = ["#Error: Could not split the translation into key:value. Review the following:"];
                    result.AddRange(originalLines.Zip(translatedLines, (original, translated) =>
                        $"  Original: {original}\n  Translated: {translated}"));
                }
            }
            return result;
        }

        /// <summary>
        /// Creates the translated output file if it does not already exist.
        /// Initializes the file with the first line from the original content.
        /// </summary>
        /// <param name="currentPath">The base directory path for output files.</param>
        /// <param name="fileName">The name of the original file.</param>
        /// <param name="fileLines">The original file's lines.</param>
        /// <returns>The full path to the translated output file.</returns>
        private async Task<string> CreateTranslatedFileIfDontExist(string currentPath, string fileName, List<string> fileLines)
        {
            string outputFolder = Path.Combine(currentPath, "TranslatedFiles", "localisation", "replace", LanguageCode);
            _ = Directory.CreateDirectory(outputFolder);
            string outputFilePath = Path.Combine(outputFolder, fileName.Replace("_ToBeTranslated", "_Translated"));

            if (!File.Exists(outputFilePath))
            {
                await File.WriteAllBytesAsync(outputFilePath, [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(fileLines[0] + Environment.NewLine)]);
            }

            return outputFilePath;
        }

        /// <summary>
        /// Sets the language code and language name based on the first line of the localization file.
        /// </summary>
        /// <param name="firstFileLine">The first line from the localization file, expected to contain the language code.</param>
        /// <returns>True if the language code is valid and set successfully; otherwise, false.</returns>
        private bool SetLanguageCode(string firstFileLine)
        {
            LanguageCode = firstFileLine.Replace(":", "");
            LanguageName = LanguagesManager.GetLanguageKey(LanguageCode);
            return !string.IsNullOrEmpty(LanguageName);
        }

        /// <summary>
        /// Reads all non-empty lines from a specified file asynchronously.
        /// Returns null if the file path is invalid or if reading fails.
        /// </summary>
        /// <param name="filePath">The path of the file to read.</param>
        /// <returns>A list of non-empty lines from the file or null on failure.</returns>
        private static async Task<List<string>?> GetFileContent(string? filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                return null;
            }

            try
            {
                return await File.ReadAllLinesAsync(filePath).ContinueWith(t => t.Result.Where(line => !string.IsNullOrWhiteSpace(line)).ToList());
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error reading file: {ex.Message}");
                return null;
            }
        }
    }
}
