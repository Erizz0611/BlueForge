using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using BlueForge.Models;
using Microsoft.Win32;

namespace BlueForge.Services
{
    public sealed class ConfigService
    {
        public string ConfigDirectory { get; private set; }
        public string ConfigFilePath { get; private set; }

        public ConfigService()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            ConfigDirectory = Path.Combine(appData, "BlueForge");
            ConfigFilePath = Path.Combine(ConfigDirectory, "config.json");
        }

        public AppConfig Load()
        {
            try
            {
                if (!File.Exists(ConfigFilePath))
                    return new AppConfig();

                byte[] bytes = File.ReadAllBytes(ConfigFilePath);
                if (bytes.Length == 0)
                    return new AppConfig();

                var serializer = CreateSerializer(typeof(AppConfig));
                using (var ms = new MemoryStream(bytes))
                {
                    var cfg = serializer.ReadObject(ms) as AppConfig;
                    if (cfg == null)
                        return new AppConfig();
                    cfg.EnsureInitialized();
                    return cfg;
                }
            }
            catch
            {
                return new AppConfig();
            }
        }

        public void Save(AppConfig config)
        {
            if (config == null) return;
            config.EnsureInitialized();

            if (!Directory.Exists(ConfigDirectory))
                Directory.CreateDirectory(ConfigDirectory);

            string tempPath = ConfigFilePath + ".tmp";
            var serializer = CreateSerializer(typeof(AppConfig));
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = JsonReaderWriterFactory.CreateJsonWriter(fs, new UTF8Encoding(false), true, true, "  "))
            {
                serializer.WriteObject(writer, config);
                writer.Flush();
            }

            if (File.Exists(ConfigFilePath))
            {
                try
                {
                    File.Replace(tempPath, ConfigFilePath, null);
                    return;
                }
                catch
                {
                    File.Delete(ConfigFilePath);
                }
            }
            File.Move(tempPath, ConfigFilePath);
        }

        public void ExportToFile(string filePath, AppConfig config, string appVersion)
        {
            config.EnsureInitialized();
            var bundle = new ExportBundle
            {
                SchemaVersion = 1,
                AppVersion = string.IsNullOrEmpty(appVersion) ? "1.0.0" : appVersion,
                ExportedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                Devices = config.Devices
            };

            var serializer = CreateSerializer(typeof(ExportBundle));
            using (var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = JsonReaderWriterFactory.CreateJsonWriter(fs, new UTF8Encoding(false), true, true, "  "))
            {
                serializer.WriteObject(writer, bundle);
                writer.Flush();
            }
        }

        public ExportBundle ImportFromFile(string filePath)
        {
            byte[] bytes = File.ReadAllBytes(filePath);
            using (var ms = new MemoryStream(bytes))
            {
                var serializer = CreateSerializer(typeof(ExportBundle));
                var bundle = serializer.ReadObject(ms) as ExportBundle;
                if (bundle == null || bundle.Devices == null)
                    throw new InvalidDataException("Invalid BlueForge JSON backup file.");
                return bundle;
            }
        }

        public static bool DetectWindowsDarkMode()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val is int)
                            return ((int)val) == 0;
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        private static DataContractJsonSerializer CreateSerializer(Type type)
        {
            var settings = new DataContractJsonSerializerSettings
            {
                UseSimpleDictionaryFormat = true
            };
            return new DataContractJsonSerializer(type, settings);
        }
    }
}
