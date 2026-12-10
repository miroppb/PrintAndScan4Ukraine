using System;
using System.IO;
using System.Text.Json;

namespace PrintAndScan4Ukraine
{
    internal static class AppSettingsManager
    {
        private const string DefaultApiBaseUrl = "https://api.example.invalid";
        private const string DefaultUpdateUrl = "https://updates.example.invalid/PrintAndScan4Ukraine/update.xml";
        private const string DefaultLogHostName = "logs.example.invalid";
        private const int DefaultLogPort = 10015;

        private static readonly string AppSettingsDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PrintAndScan4Ukraine");
        private static readonly string UserSettingsPath = Path.Combine(AppSettingsDirectory, "appsettings.json");
        private static readonly string DeploymentSettingsPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");

        private sealed class AppSettings
        {
            public string? Language { get; set; }
            public string? ApiBaseUrl { get; set; }
            public string? UpdateUrl { get; set; }
            public string? LogHostName { get; set; }
            public int? LogPort { get; set; }
        }

        private static AppSettings Load()
        {
            var deployment = Read(DeploymentSettingsPath) ?? new AppSettings();
            var user = Read(UserSettingsPath);

            return new AppSettings
            {
                Language = FirstValue(user?.Language, deployment.Language),
                ApiBaseUrl = FirstValue(user?.ApiBaseUrl, deployment.ApiBaseUrl, DefaultApiBaseUrl),
                UpdateUrl = FirstValue(user?.UpdateUrl, deployment.UpdateUrl, DefaultUpdateUrl),
                LogHostName = FirstValue(user?.LogHostName, deployment.LogHostName, DefaultLogHostName),
                LogPort = user?.LogPort ?? deployment.LogPort ?? DefaultLogPort
            };
        }

        private static string FirstValue(params string?[] values)
        {
            foreach (var value in values)
                if (!string.IsNullOrWhiteSpace(value))
                    return value.Trim();
            return string.Empty;
        }

        private static AppSettings? Read(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var json = File.ReadAllText(path);
                return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<AppSettings>(json);
            }
            catch
            {
                return null;
            }
        }

        public static string ApiBaseUrl => Load().ApiBaseUrl!.TrimEnd('/');
        public static string UpdateUrl => Load().UpdateUrl!;
        public static string LogHostName => Load().LogHostName!;
        public static int LogPort => Load().LogPort ?? DefaultLogPort;

        public static string? GetLanguage() => Load().Language;

        public static void SetLanguage(string? language)
        {
            try
            {
                if (!Directory.Exists(AppSettingsDirectory))
                    Directory.CreateDirectory(AppSettingsDirectory);

                // Preserve any other user-level overrides while updating the language.
                var settings = Read(UserSettingsPath) ?? new AppSettings();
                settings.Language = language;

                var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(UserSettingsPath, json);
            }
            catch
            {
                // swallow
            }
        }
    }
}
