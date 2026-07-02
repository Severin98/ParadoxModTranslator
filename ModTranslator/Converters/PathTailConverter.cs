using System.Globalization;
using System.IO;
using System.Windows.Data;

namespace ModTranslator.Converters
{
    /// <summary>
    /// Shortens a full file path down to the file name plus its two parent folders,
    /// so long paths don't push the file name itself out of view in the UI.
    /// </summary>
    public class PathTailConverter : IValueConverter
    {
        private const int SegmentsToKeep = 3; // file name + 2 parent folders

        public object Convert(object? value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not string path || string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            string[] segments = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);

            if (segments.Length <= SegmentsToKeep)
            {
                return path;
            }

            string tail = string.Join(Path.DirectorySeparatorChar, segments[^SegmentsToKeep..]);
            return $"...{Path.DirectorySeparatorChar}{tail}";
        }

        public object ConvertBack(object? value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
