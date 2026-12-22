using System;
using System.Windows;

namespace BlueForge.Services
{
    public sealed class LocalizationService
    {
        private string _currentLanguage = "vi";
        public string CurrentLanguage { get { return _currentLanguage; } }

        public event EventHandler LanguageChanged;

        public void Initialize(string language)
        {
            SetLanguage(string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "vi", false);
        }

        public void SetLanguage(string language, bool raiseEvent = true)
        {
            string norm = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "vi";
            _currentLanguage = norm;

            var app = Application.Current;
            if (app == null) return;

            string resName = norm == "en"
                ? "BlueForge.Localization.Strings.en.xaml"
                : "BlueForge.Localization.Strings.vi.xaml";

            var langDict = ThemeService.LoadEmbeddedDictionary(resName);
            var merged = app.Resources.MergedDictionaries;

            // Ensure slot 0 (Theme) and slot 1 (Styles) exist before slot 2 (Language)
            while (merged.Count < 2)
                merged.Add(new ResourceDictionary());

            if (merged.Count == 2)
                merged.Add(langDict);
            else
                merged[2] = langDict;

            if (raiseEvent)
            {
                var handler = LanguageChanged;
                if (handler != null)
                    handler(this, EventArgs.Empty);
            }
        }

        public static string Get(string key)
        {
            var app = Application.Current;
            if (app == null || string.IsNullOrEmpty(key))
                return key ?? string.Empty;

            object val = app.TryFindResource(key);
            return val as string ?? key;
        }

        public static string Format(string key, params object[] args)
        {
            string pattern = Get(key);
            try
            {
                return string.Format(pattern, args);
            }
            catch
            {
                return pattern;
            }
        }
    }
}
