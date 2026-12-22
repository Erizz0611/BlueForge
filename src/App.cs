using System;
using System.Windows;
using BlueForge.Services;
using BlueForge.Views;

namespace BlueForge
{
    internal static class App
    {
        [STAThread]
        private static void Main()
        {
            UpdateService.CleanupOldBinary();

            var app = new Application
            {
                ShutdownMode = ShutdownMode.OnMainWindowClose
            };

            app.DispatcherUnhandledException += (s, e) =>
            {
                e.Handled = true;
                MessageBox.Show(
                    "Unexpected error:\n" + e.Exception.Message,
                    "BlueForge",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            };

            var configService = new ConfigService();
            var config = configService.Load();

            var themeService = new ThemeService();
            themeService.Initialize(config.Theme);

            var locService = new LocalizationService();
            locService.Initialize(config.Language);

            var btService = new BluetoothService();
            var updateService = new UpdateService();

            var mainWindow = new MainWindow(
                configService,
                btService,
                themeService,
                locService,
                updateService,
                config);

            app.Run(mainWindow);
        }
    }
}
