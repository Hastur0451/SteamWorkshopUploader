using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using SteamWorkshopUploader.Models;
using SteamWorkshopUploader.Services;

namespace SteamWorkshopUploader.Cli
{
    internal static class Program
    {
        public const string Version = "1.1.0";

        private static int Main(string[] args)
        {
            var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            Console.InputEncoding = utf8NoBom;
            Console.OutputEncoding = utf8NoBom;

            if (args == null || args.Length == 0)
            {
                PrintHelp();
                return 0;
            }

            string command = args[0].Trim().ToLowerInvariant();
            if (command is "--help" or "-h" or "help")
            {
                PrintHelp();
                return 0;
            }

            if (command is "--version" or "-v" or "version")
            {
                Console.WriteLine(Version);
                return 0;
            }

            if (command == "mcp")
            {
                return McpServer.Run();
            }

            bool jsonOutput = false;
            bool quietStdout = false;
            string outputFile = null;

            try
            {
                Dictionary<string, string> opts = ParseOptions(args, 1, out HashSet<string> flags);
                jsonOutput = flags.Contains("json");
                quietStdout = flags.Contains("quiet-stdout");
                opts.TryGetValue("output-file", out outputFile);

                CliResponse response = command switch
                {
                    "games" => HandleGames(),
                    "inspect" => HandleInspect(opts),
                    "list" => HandleList(opts),
                    "info" => HandleInfo(opts),
                    "tags" => HandleTags(opts),
                    "upload" => HandleUpload(opts, flags),
                    "update" => HandleUpdate(opts, flags),
                    _ => throw new ArgumentException($"Unknown command '{command}'. Run 'swu --help' for usage.")
                };

                EmitResponse(response, jsonOutput, quietStdout, outputFile);
                return response.Ok ? 0 : 1;
            }
            catch (ArgumentException ex)
            {
                CliResponse err = CliResponse.Fail(command, "INVALID_ARGS", ex.Message);
                EmitResponse(err, jsonOutput, quietStdout, outputFile);
                return 2;
            }
            catch (WorkshopOperationException ex)
            {
                CliResponse err = CliResponse.Fail(command, ex.ErrorCode, ex.Message);
                EmitResponse(err, jsonOutput, quietStdout, outputFile);
                return 1;
            }
            catch (Exception ex)
            {
                CliResponse err = CliResponse.Fail(command, "UNEXPECTED_ERROR", ex.Message);
                EmitResponse(err, jsonOutput, quietStdout, outputFile);
                return 1;
            }
        }

        private static CliResponse HandleGames()
        {
            List<InstalledSteamGame> games = SteamLibraryScanner.ScanInstalledGames();
            return CliResponse.Success("games", new
            {
                count = games.Count,
                games
            });
        }

        private static CliResponse HandleInspect(Dictionary<string, string> opts)
        {
            string folder = RequireString(opts, "folder");
            string fullFolder = Path.GetFullPath(folder);
            ModFolderReport report = ModFolderInspector.InspectFolder(fullFolder);

            string previewPath = null;
            if (opts.TryGetValue("preview", out string explicitPreview) && !string.IsNullOrWhiteSpace(explicitPreview))
            {
                previewPath = Path.GetFullPath(explicitPreview);
            }
            else if (!string.IsNullOrWhiteSpace(report.AutoPreviewPath))
            {
                previewPath = report.AutoPreviewPath;
            }

            PreviewFileReport previewReport = !string.IsNullOrEmpty(previewPath)
                ? ModFolderInspector.InspectPreview(previewPath)
                : null;

            return CliResponse.Success("inspect", new
            {
                folder = fullFolder,
                report,
                previewPath,
                preview = previewReport
            });
        }

        private static CliResponse HandleList(Dictionary<string, string> opts)
        {
            uint appId = RequireUInt(opts, "appid");
            uint pages = GetOptionalUInt(opts, "pages", 1);
            List<WorkshopItemInfo> items = HeadlessWorkshopClient.ListPublishedItems(appId, pages);
            return CliResponse.Success("list", new
            {
                appId,
                count = items.Count,
                items
            });
        }

        private static CliResponse HandleInfo(Dictionary<string, string> opts)
        {
            uint appId = RequireUInt(opts, "appid");
            ulong itemId = RequireULong(opts, "item-id");
            WorkshopItemInfo item = HeadlessWorkshopClient.GetItemDetails(appId, itemId);
            return CliResponse.Success("info", item);
        }

        private static CliResponse HandleTags(Dictionary<string, string> opts)
        {
            uint appId = RequireUInt(opts, "appid");
            uint pages = GetOptionalUInt(opts, "pages", 2);
            List<WorkshopTagInfo> tags = HeadlessWorkshopClient.FetchWorkshopTags(appId, pages);
            return CliResponse.Success("tags", new
            {
                appId,
                count = tags.Count,
                tags
            });
        }

        private static CliResponse HandleUpload(Dictionary<string, string> opts, HashSet<string> flags)
        {
            uint appId = RequireUInt(opts, "appid");
            string folder = RequireString(opts, "folder");
            string title = RequireString(opts, "title");
            string desc = ReadOptionalTextOrFile(opts, "desc", "desc-file");
            opts.TryGetValue("preview", out string preview);
            string visibility = opts.TryGetValue("visibility", out string vis) ? vis : "private";
            List<string> tags = opts.TryGetValue("tags", out string rawTags) ? ParseTags(rawTags) : new List<string>();
            opts.TryGetValue("note", out string note);

            var req = new UploadModRequest
            {
                AppId = appId,
                Folder = folder,
                Title = title,
                Description = desc,
                PreviewFile = preview,
                Visibility = visibility,
                Tags = tags,
                ChangeNote = note,
                AllowLargePreview = flags.Contains("allow-large-preview")
            };

            WorkshopPublishResult result = HeadlessWorkshopClient.UploadNewMod(req, msg => Console.Error.WriteLine(msg));
            return CliResponse.Success("upload", result);
        }

        private static CliResponse HandleUpdate(Dictionary<string, string> opts, HashSet<string> flags)
        {
            uint appId = RequireUInt(opts, "appid");
            ulong itemId = RequireULong(opts, "item-id");
            opts.TryGetValue("folder", out string folder);
            string title = opts.TryGetValue("title", out string t) ? t : null;
            string desc = ReadOptionalTextOrFile(opts, "desc", "desc-file");
            opts.TryGetValue("preview", out string preview);
            string visibility = opts.TryGetValue("visibility", out string vis) ? vis : null;
            bool clearTags = flags.Contains("clear-tags");
            List<string> tags = !clearTags && opts.TryGetValue("tags", out string rawTags) ? ParseTags(rawTags) : null;
            opts.TryGetValue("note", out string note);

            var req = new UpdateModRequest
            {
                AppId = appId,
                ItemId = itemId,
                Folder = folder,
                Title = title,
                Description = desc,
                PreviewFile = preview,
                Visibility = visibility,
                Tags = tags,
                ClearTags = clearTags,
                ChangeNote = note,
                AllowLargePreview = flags.Contains("allow-large-preview")
            };

            WorkshopPublishResult result = HeadlessWorkshopClient.UpdateExistingMod(req, msg => Console.Error.WriteLine(msg));
            return CliResponse.Success("update", result);
        }

        private static string ReadOptionalTextOrFile(Dictionary<string, string> opts, string textKey, string fileKey)
        {
            if (opts.TryGetValue(fileKey, out string filePath) && !string.IsNullOrWhiteSpace(filePath))
            {
                string full = Path.GetFullPath(filePath);
                if (!File.Exists(full))
                    throw new ArgumentException($"File not found for --{fileKey}: {full}");
                return File.ReadAllText(full, Encoding.UTF8);
            }

            if (opts.TryGetValue(textKey, out string text))
                return text;

            return null;
        }

        private static List<string> ParseTags(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return new List<string>();

            return raw
                .Split(new[] { ',', ';', '，' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim())
                .Where(t => !string.IsNullOrEmpty(t))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static Dictionary<string, string> ParseOptions(string[] args, int startIndex, out HashSet<string> flags)
        {
            var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = startIndex; i < args.Length; i++)
            {
                string token = args[i];
                if (!token.StartsWith("--", StringComparison.Ordinal))
                    throw new ArgumentException($"Unexpected argument '{token}'. Options must use --name value.");

                string body = token[2..];
                int eqIndex = body.IndexOf('=');
                if (eqIndex >= 0)
                {
                    string key = body[..eqIndex].Trim();
                    string val = body[(eqIndex + 1)..];
                    if (string.IsNullOrEmpty(key))
                        throw new ArgumentException($"Invalid option '{token}'.");
                    opts[key] = val;
                    continue;
                }

                string optName = body.Trim();
                if (optName is "json" or "quiet-stdout" or "clear-tags" or "allow-large-preview")
                {
                    flags.Add(optName);
                    continue;
                }

                if (i + 1 >= args.Length)
                    throw new ArgumentException($"Option '--{optName}' requires a value.");

                opts[optName] = args[++i];
            }

            return opts;
        }

        private static string RequireString(Dictionary<string, string> opts, string key)
        {
            if (!opts.TryGetValue(key, out string value) || string.IsNullOrWhiteSpace(value))
                throw new ArgumentException($"Missing required option '--{key}'.");
            return value;
        }

        private static uint RequireUInt(Dictionary<string, string> opts, string key)
        {
            string raw = RequireString(opts, key);
            if (!uint.TryParse(raw.Trim(), out uint val) || val == 0)
                throw new ArgumentException($"Option '--{key}' must be a positive 32-bit integer.");
            return val;
        }

        private static uint GetOptionalUInt(Dictionary<string, string> opts, string key, uint defaultValue)
        {
            if (!opts.TryGetValue(key, out string raw) || string.IsNullOrWhiteSpace(raw))
                return defaultValue;
            if (!uint.TryParse(raw.Trim(), out uint val) || val == 0)
                throw new ArgumentException($"Option '--{key}' must be a positive 32-bit integer.");
            return val;
        }

        private static ulong RequireULong(Dictionary<string, string> opts, string key)
        {
            string raw = RequireString(opts, key);
            if (!ulong.TryParse(raw.Trim(), out ulong val) || val == 0)
                throw new ArgumentException($"Option '--{key}' must be a positive integer.");
            return val;
        }

        private static void EmitResponse(CliResponse response, bool jsonOutput, bool quietStdout, string outputFile)
        {
            string json = JsonSerializer.Serialize(response, WorkshopJson.Options);

            if (!string.IsNullOrWhiteSpace(outputFile))
            {
                string fullPath = Path.GetFullPath(outputFile);
                string parent = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(parent))
                    Directory.CreateDirectory(parent);
                File.WriteAllText(fullPath, json, new UTF8Encoding(false));
            }

            if (quietStdout)
                return;

            if (jsonOutput)
            {
                Console.Out.WriteLine(json);
                return;
            }

            if (!response.Ok)
            {
                Console.Error.WriteLine($"[{response.ErrorCode}] {response.Error}");
                return;
            }

            Console.Out.WriteLine(json);
        }

        private static void PrintHelp()
        {
            Console.WriteLine($"""
                Steam Workshop Uploader CLI & MCP Server (swu) v{Version}

                Usage:
                  swu games [--json]
                  swu inspect --folder <dir> [--preview <file>] [--json]
                  swu list --appid <id> [--pages <n>] [--json]
                  swu info --appid <id> --item-id <id> [--json]
                  swu tags --appid <id> [--pages <n>] [--json]
                  swu upload --appid <id> --folder <dir> --title <title> [options]
                  swu update --appid <id> --item-id <id> [options]
                  swu mcp

                Common options for upload / update:
                  --folder <dir>          Mod content folder (required for upload; optional for update)
                  --title <text>          Workshop item title (required for upload)
                  --desc <text>           Workshop item description
                  --desc-file <file>      Read description from UTF-8 file
                  --preview <file>        Preview image path (PNG/JPG/GIF/BMP, <= 1 MB recommended)
                  --visibility <mode>     private | friends | public | unlisted (default: private on upload)
                  --tags "tag1,tag2"      Comma-separated tags
                  --clear-tags            Clear all tags (update only)
                  --note <text>           Change note / changelog
                  --allow-large-preview   Allow preview images larger than 1 MB
                  --json                  Emit structured JSON response to stdout
                  --output-file <file>    Write structured JSON response to a file
                  --quiet-stdout          Suppress stdout (used with --output-file)

                AI / MCP mode:
                  swu mcp                 Start Model Context Protocol (MCP) server over stdio JSON-RPC 2.0
                """);
        }
    }
}
