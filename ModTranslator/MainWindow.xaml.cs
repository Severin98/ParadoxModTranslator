using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using ModTranslator.BLL.Services.GenerateFilesForTranslation;
using ModTranslator.BLL.Services.TranslateFiles;
using ModTranslator.BLL.Services.ValidateFiles;
using ModTranslator.BO.Constants;
using ModTranslator.BO.Objects.Requests;

namespace ModTranslator
{
    public partial class MainWindow : Window
    {
        private readonly IGenerateFileToTranslateService _generateFileToTranslateService;
        private readonly ITranslateFilesService _translateFileService;
        private readonly IValidateFilesService _validateFilesService;

        private readonly ObservableCollection<string> selectedFilesToGenerate = [];
        private readonly ObservableCollection<string> selectedFilesToTranslate = [];

        private string? _detectedFromLanguageCode;

        public MainWindow(
            IGenerateFileToTranslateService generateFileToTranslateService,
            ITranslateFilesService translateFileService,
            IValidateFilesService validateFilesService
            )
        {
            _generateFileToTranslateService = generateFileToTranslateService;
            _translateFileService = translateFileService;
            _validateFilesService = validateFilesService;

            InitializeComponent();

            generateFilesListBox.ItemsSource = selectedFilesToGenerate;
            translateFilesListBox.ItemsSource = selectedFilesToTranslate;

            selectedFilesToGenerate.CollectionChanged += (_, _) =>
            {
                UpdateHintVisibility(generateFilesHint, selectedFilesToGenerate);
                UpdateDetectedSourceLanguage();
            };
            selectedFilesToTranslate.CollectionChanged += (_, _) => UpdateHintVisibility(translateFilesHint, selectedFilesToTranslate);
            UpdateHintVisibility(generateFilesHint, selectedFilesToGenerate);
            UpdateHintVisibility(translateFilesHint, selectedFilesToTranslate);

            LoadLanguages();
            toLanguageCombo.SelectionChanged += (_, _) => UpdateDetectedSourceLanguage();
            UpdateDetectedSourceLanguage();
        }

        #region Main Functions

        private async void GenerateButton_Click(object sender, RoutedEventArgs e)
        {
            if (_detectedFromLanguageCode == null)
            {
                _ = MessageBox.Show(
                    "Couldn't determine a single source language from the selected files.",
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                DisableUI();

                string? translateTo = toLanguageCombo.SelectedValue?.ToString();
                string currentPath = Path.Combine(Directory.GetCurrentDirectory(), "Files");

                GenerateFileToTranslateRequest request = new()
                {
                    FromLanguage = _detectedFromLanguageCode,
                    ToLanguage = translateTo ?? "",
                    Files = [.. selectedFilesToGenerate],
                    FolderPath = currentPath
                };

                (string message, List<string> generatedFiles) = await _generateFileToTranslateService.GenerateFile(request);

                foreach (string generatedFile in generatedFiles)
                {
                    AddIfNew(selectedFilesToTranslate, generatedFile);
                }

                _ = MessageBox.Show(message, "Success", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                _ = MessageBox.Show($"Error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                EnableUI();
            }
        }

        private async void ValidateButton_Click(object sender, RoutedEventArgs e)
        {
            if (_detectedFromLanguageCode == null)
            {
                _ = MessageBox.Show(
                    "Couldn't determine a single source language from the selected files.",
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            string? translateTo = toLanguageCombo.SelectedValue?.ToString();
            string currentPath = Path.Combine(Directory.GetCurrentDirectory(), "Files");

            RunValidationRequest request = new()
            {
                FromLanguage = _detectedFromLanguageCode,
                ToLanguage = translateTo ?? "",
                Files = [.. selectedFilesToGenerate],
                FolderPath = currentPath
            };

            (bool isSuccess, string message) = await _validateFilesService.RunValidation(request);
            _ = MessageBox.Show(message, isSuccess ? "Success" : "Error", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private async void TranslateButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                DisableUI();

                string currentPath = Path.Combine(Directory.GetCurrentDirectory(), "Files");

                TranslationRequest request = new()
                {
                    CurrentPath = currentPath,
                    Files = [.. selectedFilesToTranslate]
                };

                (bool isSuccess, string message) = await _translateFileService.TranslateFiles(request);
                _ = MessageBox.Show(message, isSuccess ? "Success" : "Error", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                _ = MessageBox.Show($"Error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                EnableUI();
            }
        }

        #endregion


        #region Manage Files

        private static void SelectFiles(ObservableCollection<string> targetList)
        {
            OpenFileDialog ofd = new()
            {
                Multiselect = true,
                Title = "Select YAML files",
                Filter = "YAML files (*.yml)|*.yml"
            };

            if (ofd.ShowDialog() != true)
            {
                return;
            }

            AddPaths(targetList, ofd.FileNames);
        }

        private void AddFilesToGenerateButton_Click(object sender, RoutedEventArgs e)
        {
            SelectFiles(selectedFilesToGenerate);
        }

        private void AddFilesToTranslateButton_Click(object sender, RoutedEventArgs e)
        {
            SelectFiles(selectedFilesToTranslate);
        }

        #endregion


        #region Drag and Drop

        private void GenerateFilesListBox_Drop(object sender, DragEventArgs e)
        {
            HandleDrop(sender, e, selectedFilesToGenerate);
        }

        private void TranslateFilesListBox_Drop(object sender, DragEventArgs e)
        {
            HandleDrop(sender, e, selectedFilesToTranslate);
        }

        private void HandleDrop(object sender, DragEventArgs e, ObservableCollection<string> targetList)
        {
            ResetDropTarget(sender);

            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
            {
                AddPaths(targetList, paths);
            }
        }

        private void FileListBox_DragEnter(object sender, DragEventArgs e)
        {
            FileListBox_DragOver(sender, e);

            if (sender is ListBox listBox && e.Effects != DragDropEffects.None)
            {
                listBox.Background = (Brush)FindResource("DragHighlightBackgroundBrush");
                listBox.BorderBrush = (Brush)FindResource("AccentBrush");
            }
        }

        private void FileListBox_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void FileListBox_DragLeave(object sender, DragEventArgs e)
        {
            ResetDropTarget(sender);
        }

        private void ResetDropTarget(object sender)
        {
            if (sender is ListBox listBox)
            {
                listBox.Background = (Brush)FindResource("FileListBackgroundBrush");
                listBox.BorderBrush = (Brush)FindResource("CardBorderBrush");
            }
        }

        private static readonly string[] YamlExtensions = [".yml"];

        private static void AddPaths(ObservableCollection<string> targetList, IEnumerable<string> paths)
        {
            foreach (string path in paths)
            {
                if (Directory.Exists(path))
                {
                    IEnumerable<string> ymlFiles = Directory
                        .EnumerateFiles(path, "*", SearchOption.AllDirectories)
                        .Where(file => YamlExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase));

                    foreach (string file in ymlFiles)
                    {
                        AddIfNew(targetList, file);
                    }
                }
                else if (File.Exists(path) && YamlExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                {
                    AddIfNew(targetList, path);
                }
            }
        }

        private static void AddIfNew(ObservableCollection<string> targetList, string file)
        {
            if (!targetList.Contains(file))
            {
                targetList.Add(file);
            }
        }

        private static void UpdateHintVisibility(TextBlock hint, ObservableCollection<string> list)
        {
            hint.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        #endregion


        #region Manage Files (remove/clear)

        private void RemoveGenerateFile_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { DataContext: string filePath })
            {
                selectedFilesToGenerate.Remove(filePath);
            }
        }

        private void RemoveTranslateFile_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { DataContext: string filePath })
            {
                selectedFilesToTranslate.Remove(filePath);
            }
        }

        private void ClearGenerateButton_Click(object sender, RoutedEventArgs e)
        {
            selectedFilesToGenerate.Clear();
        }

        private void ClearTranslateButton_Click(object sender, RoutedEventArgs e)
        {
            selectedFilesToTranslate.Clear();
        }

        #endregion


        #region Manage Languages

        private void LoadLanguages()
        {
            BindLanguageComboBox(toLanguageCombo);
        }

        private static void BindLanguageComboBox(ComboBox comboBox)
        {
            comboBox.ItemsSource = LanguagesManager.LanguageRecords.ToList();
        }

        /// <summary>
        /// Detects the source language from the files selected to generate. The selection is expected
        /// to contain both the original-language files and, optionally, already (partially) translated
        /// files in the target language - so detection looks for a recognizable language code other
        /// than the selected "To language" one. Generate/Validate are only enabled when exactly one
        /// such source-language code is found.
        /// </summary>
        private void UpdateDetectedSourceLanguage()
        {
            string? toLanguageCode = toLanguageCombo.SelectedValue?.ToString();

            List<string> matchedCodes = [.. LanguagesManager.LanguageRecords.Values
                .Where(code => code != toLanguageCode)
                .Where(code => selectedFilesToGenerate.Any(file =>
                    Path.GetFileNameWithoutExtension(file).Contains(code, StringComparison.OrdinalIgnoreCase)))];

            if (matchedCodes.Count == 1)
            {
                string code = matchedCodes[0];
                string languageName = LanguagesManager.LanguageRecords.First(kv => kv.Value == code).Key;

                _detectedFromLanguageCode = code;
                detectedLanguageText.Text = languageName;
                detectedLanguageText.Foreground = (Brush)FindResource("TextPrimaryBrush");
            }
            else
            {
                _detectedFromLanguageCode = null;

                if (selectedFilesToGenerate.Count == 0)
                {
                    detectedLanguageText.Text = "Add files to detect the source language automatically.";
                    detectedLanguageText.Foreground = (Brush)FindResource("TextSecondaryBrush");
                }
                else if (string.IsNullOrEmpty(toLanguageCode))
                {
                    detectedLanguageText.Text = "Select a To language first to detect the source language.";
                    detectedLanguageText.Foreground = (Brush)FindResource("TextSecondaryBrush");
                }
                else if (matchedCodes.Count == 0)
                {
                    detectedLanguageText.Text = "No recognizable source language code found in the selected file names.";
                    detectedLanguageText.Foreground = (Brush)FindResource("DangerBrush");
                }
                else
                {
                    detectedLanguageText.Text = "Multiple source languages detected. Select files for a single source language (plus the target language) only.";
                    detectedLanguageText.Foreground = (Brush)FindResource("DangerBrush");
                }
            }

            generateButton.IsEnabled = _detectedFromLanguageCode != null;
            validateButton.IsEnabled = _detectedFromLanguageCode != null;
        }

        #endregion


        private void DisableUI()
        {
            addFilesToGenerateButton.IsEnabled = false;
            addFilesToTranslateButton.IsEnabled = false;
            clearGenerateButton.IsEnabled = false;
            clearTranslateButton.IsEnabled = false;
            generateButton.IsEnabled = false;
            translateButton.IsEnabled = false;
            validateButton.IsEnabled = false;
        }

        private void EnableUI()
        {
            addFilesToGenerateButton.IsEnabled = true;
            addFilesToTranslateButton.IsEnabled = true;
            clearGenerateButton.IsEnabled = true;
            clearTranslateButton.IsEnabled = true;
            translateButton.IsEnabled = true;

            // Generate/Validate are re-enabled only if the source language is still unambiguous.
            UpdateDetectedSourceLanguage();
        }
    }
}
