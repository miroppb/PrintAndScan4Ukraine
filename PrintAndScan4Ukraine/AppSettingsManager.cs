using System;
using System.IO;
using System.Text.Json;

namespace PrintAndScan4Ukraine
{
    internal static class AppSettingsManager
    {
        private static readonly string AppSettingsDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PrintAndScan4Ukraine");
        private static readonly string AppSettingsPath = Path.Combine(AppSettingsDirectory, "appsettings.json");
        private static readonly string LegacyAppSettingsPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");

        private class AppSettings
        {
            public string? Language { get; set; }
        }

        public static string? GetLanguage()
        {
            try
            {
                // Prefer the per-user location; fall back to the legacy
                // (install/extraction directory) location for migration.
                string path = File.Exists(AppSettingsPath) ? AppSettingsPath
                    : File.Exists(LegacyAppSettingsPath) ? LegacyAppSettingsPath
                    : AppSettingsPath;

                if (!File.Exists(path))
                    return null;
                var json = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(json))
                    return null;
                var settings = JsonSerializer.Deserialize<AppSettings>(json);
                return settings?.Language;
            }
            catch
            {
                return null;
            }
        }

        public static void SetLanguage(string? language)
        {
            try
            {
                if (!Directory.Exists(AppSettingsDirectory))
                    Directory.CreateDirectory(AppSettingsDirectory);

                var settings = new AppSettings { Language = language };
                var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(AppSettingsPath, json);
            }
            catch
            {
                // swallow
            }
        }
    }
}
