using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SteamWorkshopUploader.Services
{
    public sealed class InstalledSteamGame
    {
        public uint AppId { get; init; }
        public string Name { get; init; } = string.Empty;
        public string InstallPath { get; init; } = string.Empty;

        public override string ToString() =>
            string.IsNullOrWhiteSpace(Name) ? AppId.ToString() : $"{AppId} - {Name}";
    }

    public static class SteamLibraryScanner
    {
        private static readonly Regex VdfPathRegex = new("\"path\"\\s+\"([^\"]+)\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex VdfLegacyPathRegex = new("\"\\d+\"\\s+\"([A-Za-z]:\\\\\\\\[^\"]+)\"", RegexOptions.Compiled);
        private static readonly Regex AcfAppIdRegex = new("\"appid\"\\s+\"(\\d+)\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex AcfNameRegex = new("\"name\"\\s+\"([^\"]+)\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex AcfInstallDirRegex = new("\"installdir\"\\s+\"([^\"]+)\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static List<InstalledSteamGame> ScanInstalledGames()
        {
            var gamesById = new Dictionary<uint, InstalledSteamGame>();

            try
            {
                string steamRoot = FindSteamRootPath();
                if (string.IsNullOrWhiteSpace(steamRoot))
                    return new List<InstalledSteamGame>();

                HashSet<string> steamAppsDirs = CollectSteamAppsDirectories(steamRoot);
                foreach (string steamAppsDir in steamAppsDirs)
                {
                    if (!Directory.Exists(steamAppsDir))
                        continue;

                    string[] manifests;
                    try
                    {
                        manifests = Directory.GetFiles(steamAppsDir, "appmanifest_*.acf", SearchOption.TopDirectoryOnly);
                    }
                    catch
                    {
                        continue;
                    }

                    foreach (string manifestPath in manifests)
                    {
                        InstalledSteamGame game = ParseManifest(steamAppsDir, manifestPath);
                        if (game == null || ShouldExcludeRuntime(game))
                            continue;

                        gamesById[game.AppId] = game;
                    }
                }
            }
            catch
            {
                // Ignore registry/IO errors when scanning Steam libraries
            }

            return gamesById.Values
                .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(g => g.AppId)
                .ToList();
        }

        private static string FindSteamRootPath()
        {
            string[] candidates =
            {
                ReadRegistryString(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath"),
                ReadRegistryString(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
                @"C:\Program Files (x86)\Steam"
            };

            foreach (string candidate in candidates)
            {
                if (!string.IsNullOrWhiteSpace(candidate))
                {
                    string normalized = candidate.Replace('/', '\\').TrimEnd('\\');
                    if (Directory.Exists(normalized))
                        return normalized;
                }
            }

            return string.Empty;
        }

        private static string ReadRegistryString(string keyName, string valueName)
        {
            try
            {
                return Registry.GetValue(keyName, valueName, null) as string;
            }
            catch
            {
                return null;
            }
        }

        private static HashSet<string> CollectSteamAppsDirectories(string steamRoot)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string primarySteamApps = Path.Combine(steamRoot, "steamapps");
            result.Add(primarySteamApps);

            string libraryVdf = Path.Combine(primarySteamApps, "libraryfolders.vdf");
            if (!File.Exists(libraryVdf))
                return result;

            try
            {
                string content = File.ReadAllText(libraryVdf);
                AddLibraryMatches(result, content, VdfPathRegex);
                AddLibraryMatches(result, content, VdfLegacyPathRegex);
            }
            catch
            {
                // Ignore unreadable libraryfolders.vdf
            }

            return result;
        }

        private static void AddLibraryMatches(HashSet<string> result, string content, Regex regex)
        {
            foreach (Match match in regex.Matches(content))
            {
                if (!match.Success || match.Groups.Count < 2)
                    continue;

                string rawPath = match.Groups[1].Value;
                string unescaped = rawPath.Replace("\\\\", "\\").Replace('/', '\\').Trim().TrimEnd('\\');
                if (string.IsNullOrWhiteSpace(unescaped))
                    continue;

                string steamAppsPath = Path.Combine(unescaped, "steamapps");
                result.Add(steamAppsPath);
            }
        }

        private static InstalledSteamGame ParseManifest(string steamAppsDir, string manifestPath)
        {
            try
            {
                string content = File.ReadAllText(manifestPath);
                Match appIdMatch = AcfAppIdRegex.Match(content);
                if (!appIdMatch.Success || !uint.TryParse(appIdMatch.Groups[1].Value, out uint appId) || appId == 0)
                    return null;

                Match nameMatch = AcfNameRegex.Match(content);
                string name = nameMatch.Success ? nameMatch.Groups[1].Value.Trim() : string.Empty;

                Match dirMatch = AcfInstallDirRegex.Match(content);
                string installDir = dirMatch.Success ? dirMatch.Groups[1].Value.Trim() : string.Empty;
                string fullInstallPath = !string.IsNullOrEmpty(installDir)
                    ? Path.Combine(steamAppsDir, "common", installDir)
                    : string.Empty;

                return new InstalledSteamGame
                {
                    AppId = appId,
                    Name = name,
                    InstallPath = fullInstallPath
                };
            }
            catch
            {
                return null;
            }
        }

        private static bool ShouldExcludeRuntime(InstalledSteamGame game)
        {
            if (game.AppId == 228980)
                return true;

            if (string.IsNullOrWhiteSpace(game.Name))
                return false;

            return game.Name.StartsWith("Proton ", StringComparison.OrdinalIgnoreCase)
                || game.Name.StartsWith("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase)
                || game.Name.StartsWith("Steamworks Common Redistributables", StringComparison.OrdinalIgnoreCase);
        }
    }
}
