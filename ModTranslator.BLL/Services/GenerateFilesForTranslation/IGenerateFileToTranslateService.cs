using ModTranslator.BO.Objects.Requests;

namespace ModTranslator.BLL.Services.GenerateFilesForTranslation
{
    public interface IGenerateFileToTranslateService
    {
        /// <summary>
        /// Generates translation files by comparing original and new language localization files,
        /// extracting missing keys, and creating YAML files for translation.
        /// </summary>
        /// <param name="request">The request containing folder path, files, and language details.</param>
        /// <returns>
        /// A tuple (string message, List&lt;string&gt; generatedFiles):
        /// - <c>message</c>: a string summarizing any warnings and the total amount of lines to translate.
        /// - <c>generatedFiles</c>: the full paths of the "ToBeTranslated" files that were written.
        /// </returns>
        Task<(string message, List<string> generatedFiles)> GenerateFile(
            GenerateFileToTranslateRequest request);
    }
}
