using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;

namespace BlueForge.Services
{
    public sealed class ThemeService
    {
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private bool _isDark;
        public bool IsDark { get { return _isDark; } }
        public static bool CurrentIsDark { get; private set; }

        public event EventHandler ThemeChanged;

        public static void ApplyWindowTitleBarTheme(Window window, bool isDark)
        {
            if (window == null) return;
            try
            {
                var helper = new WindowInteropHelper(window);
                IntPtr hwnd = helper.Handle;
                if (hwnd == IntPtr.Zero) return;

                int useDark = isDark ? 1 : 0;
                int hr = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));
                if (hr != 0)
                    DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref useDark, sizeof(int));
            }
            catch
            {
            }
        }

        public void Initialize(string themeSetting)
        {
            bool dark;
            if (string.Equals(themeSetting, "dark", StringComparison.OrdinalIgnoreCase))
                dark = true;
            else if (string.Equals(themeSetting, "light", StringComparison.OrdinalIgnoreCase))
                dark = false;
            else
                dark = ConfigService.DetectWindowsDarkMode();

            ApplyThemeAndStyles(dark);
        }

        public void SetTheme(bool isDark)
        {
            if (_isDark == isDark && Application.Current != null && Application.Current.Resources.MergedDictionaries.Count >= 2)
                return;

            ApplyThemeAndStyles(isDark);
            var handler = ThemeChanged;
            if (handler != null)
                handler(this, EventArgs.Empty);
        }

        private void ApplyThemeAndStyles(bool isDark)
        {
            _isDark = isDark;
            CurrentIsDark = isDark;
            var app = Application.Current;
            if (app == null) return;

            string themeRes = isDark
                ? "BlueForge.Themes.DarkTheme.xaml"
                : "BlueForge.Themes.LightTheme.xaml";

            ResourceDictionary themeDict = LoadEmbeddedDictionary(themeRes);
            var merged = app.Resources.MergedDictionaries;

            if (merged.Count == 0)
            {
                merged.Add(themeDict);
                merged.Add(LoadEmbeddedDictionary("BlueForge.Themes.Styles.xaml"));
            }
            else
            {
                merged[0] = themeDict;
                if (merged.Count < 2)
                    merged.Add(LoadEmbeddedDictionary("BlueForge.Themes.Styles.xaml"));
            }
        }

        internal static ResourceDictionary LoadEmbeddedDictionary(string logicalName)
        {
            var asm = Assembly.GetExecutingAssembly();
            using (Stream stream = asm.GetManifestResourceStream(logicalName))
            {
                if (stream == null)
                    throw new InvalidOperationException("Embedded resource not found: " + logicalName);
                var dict = XamlReader.Load(stream) as ResourceDictionary;
                if (dict == null)
                    throw new InvalidOperationException("Failed to load ResourceDictionary: " + logicalName);
                return dict;
            }
        }
    }
}
