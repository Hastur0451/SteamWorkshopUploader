using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace SteamWorkshopUploader.Services
{
    public sealed class RecentAppEntry
    {
        public uint AppId { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    public sealed class AppProfile
    {
        public string LastFolder { get; set; } = string.Empty;
        public string LastPreview { get; set; } = string.Empty;
        public string LastWorkshopId { get; set; } = string.Empty;
    }

    public sealed class UploaderSettings
    {
        public uint LastAppId { get; set; }
        public List<RecentAppEntry> RecentApps { get; set; } = new();
        public Dictionary<string, AppProfile> Profiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public static class SettingsStore
    {
        private const string SettingsFileName = "uploader_settings.json";
        private const int MaxRecentApps = 20;

        public static string SettingsPath => Path.Combine(AppContext.BaseDirectory, SettingsFileName);

        public static UploaderSettings Load()
        {
            try
            {
                if (!File.Exists(SettingsPath))
                    return new UploaderSettings();

                string json = File.ReadAllText(SettingsPath);
                UploaderSettings cfg = JsonSerializer.Deserialize<UploaderSettings>(json);
                if (cfg == null)
                    return new UploaderSettings();

                cfg.RecentApps ??= new List<RecentAppEntry>();
                cfg.Profiles = cfg.Profiles != null
                    ? new Dictionary<string, AppProfile>(cfg.Profiles, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, AppProfile>(StringComparer.OrdinalIgnoreCase);

                return cfg;
            }
            catch
            {
                return new UploaderSettings();
            }
        }

        public static void Save(UploaderSettings settings)
        {
            if (settings == null)
                return;

            try
            {
                string json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(SettingsPath, json);
            }
            catch
            {
                // Ignore settings write errors
            }
        }

        public static void UpsertRecentApp(UploaderSettings settings, uint appId, string name)
        {
            if (settings == null || appId == 0)
                return;

            settings.RecentApps ??= new List<RecentAppEntry>();

            string cleanName = (name ?? string.Empty).Trim();
            int existingIndex = settings.RecentApps.FindIndex(e => e.AppId == appId);
            if (existingIndex >= 0)
            {
                if (string.IsNullOrEmpty(cleanName))
                    cleanName = settings.RecentApps[existingIndex].Name ?? string.Empty;
                settings.RecentApps.RemoveAt(existingIndex);
            }

            settings.RecentApps.Insert(0, new RecentAppEntry
            {
                AppId = appId,
                Name = cleanName
            });

            if (settings.RecentApps.Count > MaxRecentApps)
            {
                settings.RecentApps.RemoveRange(MaxRecentApps, settings.RecentApps.Count - MaxRecentApps);
            }
        }

        public static AppProfile GetOrCreateProfile(UploaderSettings settings, uint appId)
        {
            settings.Profiles ??= new Dictionary<string, AppProfile>(StringComparer.OrdinalIgnoreCase);
            string key = appId.ToString();
            if (!settings.Profiles.TryGetValue(key, out AppProfile profile) || profile == null)
            {
                profile = new AppProfile();
                settings.Profiles[key] = profile;
            }
            return profile;
        }
    }
}
