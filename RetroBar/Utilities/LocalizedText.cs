using System.Windows;

namespace RetroBar.Utilities
{
    internal static class LocalizedText
    {
        internal static string Get(string key) => (string)Application.Current.FindResource(key);

        internal static string Format(string key, object value) => string.Format(Get(key), value);
    }
}
