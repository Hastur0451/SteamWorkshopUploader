using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace SteamWorkshopUploader
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Environment.CurrentDirectory = AppContext.BaseDirectory;

            uint? cliAppId = ParseCliAppId(args);

            ApplicationConfiguration.Initialize();
            Application.Run(new MainForm(cliAppId));
        }

        private static uint? ParseCliAppId(string[] args)
        {
            if (args == null || args.Length == 0)
                return null;

            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--appid", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    if (uint.TryParse(args[i + 1].Trim(), out uint appId) && appId > 0)
                        return appId;
                }
                else if (args[i].StartsWith("--appid=", StringComparison.OrdinalIgnoreCase))
                {
                    string val = args[i]["--appid=".Length..].Trim();
                    if (uint.TryParse(val, out uint appId) && appId > 0)
                        return appId;
                }
            }

            return null;
        }

        public static void PrepareSteamAppId(uint appId)
        {
            string appIdText = appId.ToString();
            string appIdPath = Path.Combine(AppContext.BaseDirectory, "steam_appid.txt");
            File.WriteAllText(appIdPath, appIdText);
            Environment.SetEnvironmentVariable("SteamAppId", appIdText);
            Environment.SetEnvironmentVariable("SteamGameId", appIdText);
        }

        public static bool RelaunchWithAppId(uint appId)
        {
            string exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
                return false;

            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = $"--appid {appId}",
                WorkingDirectory = AppContext.BaseDirectory,
                UseShellExecute = false
            };

            Process.Start(startInfo);
            return true;
        }
    }
}
