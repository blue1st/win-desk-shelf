using System;
using System.IO;
using System.Text.Json;

namespace DeskShelf
{
    public class AppSettingsData
    {
        public bool AutoRestoreDisplayLayouts { get; set; } = true;
        public bool AutoCheckForUpdates { get; set; } = true;
        public bool SkipCommonDesktopEvacuateConfirm { get; set; } = false;
        public DateTimeOffset? LastUpdateCheckUtc { get; set; }
        public string? LastNotifiedUpdateTag { get; set; }
        public string? SkippedUpdateTag { get; set; }
        public string? LatestReleaseETag { get; set; }
        public GitHubRelease? CachedLatestRelease { get; set; }
    }

    public sealed class AppSettings
    {
        private static AppSettings? _instance;
        public static AppSettings Instance => _instance ??= new AppSettings();

        private readonly object _lock = new();
        private readonly string _settingsPath;
        private AppSettingsData _data;

        public AppSettingsData Data => _data;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        public static string AppDataDirectory
        {
            get
            {
                var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                var dir = Path.Combine(appData, "DeskShelf");
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                return dir;
            }
        }

        private AppSettings()
            : this(Path.Combine(AppDataDirectory, "settings.json"))
        {
        }

        internal AppSettings(string settingsPath)
        {
            _settingsPath = settingsPath;
            _data = LoadInternal();
        }

        private AppSettingsData LoadInternal()
        {
            try
            {
                if (File.Exists(_settingsPath))
                {
                    var json = File.ReadAllText(_settingsPath);
                    var loaded = JsonSerializer.Deserialize<AppSettingsData>(json, JsonOptions);
                    if (loaded != null)
                    {
                        return loaded;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to load settings: {ex.Message}");
            }

            return new AppSettingsData();
        }

        public void Save()
        {
            lock (_lock)
            {
                try
                {
                    var dir = Path.GetDirectoryName(_settingsPath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    var json = JsonSerializer.Serialize(_data, JsonOptions);
                    var tempPath = _settingsPath + ".tmp";
                    File.WriteAllText(tempPath, json);
                    File.Move(tempPath, _settingsPath, overwrite: true);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to save settings: {ex.Message}");
                }
            }
        }

        public void Update(Action<AppSettingsData> mutate)
        {
            lock (_lock)
            {
                mutate(_data);
            }
            Save();
        }
    }
}
