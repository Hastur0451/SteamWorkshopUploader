using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SteamWorkshopUploader.Models;
using SteamWorkshopUploader.Services;

namespace SteamWorkshopUploader.Cli
{
    internal static class McpServer
    {
        private const string ServerName = "steam-workshop-uploader";
        private const string DefaultProtocolVersion = "2024-11-05";

        public static int Run()
        {
            Console.Error.WriteLine($"[{ServerName}] MCP stdio server v{Program.Version} started.");

            string line;
            while ((line = Console.In.ReadLine()) != null)
            {
                line = line.TrimStart('\uFEFF');
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                JsonNode requestNode;
                try
                {
                    requestNode = JsonNode.Parse(line);
                }
                catch (Exception ex)
                {
                    WriteError(null, -32700, $"Parse error: {ex.Message}");
                    continue;
                }

                if (requestNode is not JsonObject req)
                {
                    WriteError(null, -32600, "Invalid Request: expected JSON object.");
                    continue;
                }

                JsonNode idNode = req["id"]?.DeepClone();
                bool isNotification = !req.ContainsKey("id");
                string method = req["method"]?.GetValue<string>() ?? string.Empty;
                JsonObject parameters = req["params"] as JsonObject;

                if (string.IsNullOrEmpty(method))
                {
                    if (!isNotification)
                        WriteError(idNode, -32600, "Invalid Request: missing method.");
                    continue;
                }

                try
                {
                    switch (method)
                    {
                        case "initialize":
                            HandleInitialize(idNode, parameters);
                            break;
                        case "notifications/initialized":
                        case "notifications/cancelled":
                            // Notifications require no response
                            break;
                        case "ping":
                            if (!isNotification)
                                WriteResult(idNode, new JsonObject());
                            break;
                        case "tools/list":
                            if (!isNotification)
                                WriteResult(idNode, BuildToolsListResult());
                            break;
                        case "tools/call":
                            if (!isNotification)
                                HandleToolCall(idNode, parameters);
                            break;
                        default:
                            if (!isNotification)
                                WriteError(idNode, -32601, $"Method not found: {method}");
                            break;
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[{ServerName}] Error handling '{method}': {ex.Message}");
                    if (!isNotification)
                        WriteError(idNode, -32603, $"Internal error: {ex.Message}");
                }
            }

            return 0;
        }

        private static void HandleInitialize(JsonNode idNode, JsonObject parameters)
        {
            string protocolVersion = DefaultProtocolVersion;
            if (parameters?["protocolVersion"] is JsonValue pv && pv.TryGetValue<string>(out string requested) && !string.IsNullOrWhiteSpace(requested))
            {
                protocolVersion = requested;
            }

            var result = new JsonObject
            {
                ["protocolVersion"] = protocolVersion,
                ["capabilities"] = new JsonObject
                {
                    ["tools"] = new JsonObject()
                },
                ["serverInfo"] = new JsonObject
                {
                    ["name"] = ServerName,
                    ["version"] = Program.Version
                }
            };

            WriteResult(idNode, result);
        }

        private static void HandleToolCall(JsonNode idNode, JsonObject parameters)
        {
            string name = parameters?["name"]?.GetValue<string>() ?? string.Empty;
            JsonObject args = parameters?["arguments"] as JsonObject ?? new JsonObject();

            if (string.IsNullOrEmpty(name))
            {
                WriteError(idNode, -32602, "Missing tool name.");
                return;
            }

            CliResponse response = name switch
            {
                "scan_steam_games" => CallScanGames(),
                "inspect_mod_folder" => CallInspectFolder(args),
                "list_workshop_items" => RunWorkerSubprocess("list", BuildListArgs(args)),
                "get_workshop_item" => RunWorkerSubprocess("info", BuildInfoArgs(args)),
                "list_workshop_tags" => RunWorkerSubprocess("tags", BuildTagsArgs(args)),
                "upload_workshop_mod" => CallUploadMod(args),
                "update_workshop_mod" => CallUpdateMod(args),
                _ => CliResponse.Fail(name, "UNKNOWN_TOOL", $"Unknown tool: {name}")
            };

            string text = JsonSerializer.Serialize(response, WorkshopJson.Options);
            var result = new JsonObject
            {
                ["content"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["type"] = "text",
                        ["text"] = text
                    }
                },
                ["isError"] = !response.Ok
            };

            WriteResult(idNode, result);
        }

        private static CliResponse CallScanGames()
        {
            List<InstalledSteamGame> games = SteamLibraryScanner.ScanInstalledGames();
            return CliResponse.Success("scan_steam_games", new
            {
                count = games.Count,
                games
            });
        }

        private static CliResponse CallInspectFolder(JsonObject args)
        {
            if (!TryGetString(args, "folder", out string folder))
                return CliResponse.Fail("inspect_mod_folder", "INVALID_ARGS", "Parameter 'folder' is required.");

            string fullFolder = Path.GetFullPath(folder);
            ModFolderReport report = ModFolderInspector.InspectFolder(fullFolder);

            string previewPath = null;
            if (TryGetString(args, "preview", out string explicitPreview))
                previewPath = Path.GetFullPath(explicitPreview);
            else if (!string.IsNullOrWhiteSpace(report.AutoPreviewPath))
                previewPath = report.AutoPreviewPath;

            PreviewFileReport preview = !string.IsNullOrEmpty(previewPath)
                ? ModFolderInspector.InspectPreview(previewPath)
                : null;

            return CliResponse.Success("inspect_mod_folder", new
            {
                folder = fullFolder,
                report,
                previewPath,
                preview
            });
        }

        private static List<string> BuildListArgs(JsonObject args)
        {
            if (!TryGetUInt(args, "appId", out uint appId))
                throw new ArgumentException("Parameter 'appId' must be a positive integer.");

            var cliArgs = new List<string> { "list", "--appid", appId.ToString() };
            if (TryGetUInt(args, "pages", out uint pages))
            {
                cliArgs.Add("--pages");
                cliArgs.Add(pages.ToString());
            }
            return cliArgs;
        }

        private static List<string> BuildInfoArgs(JsonObject args)
        {
            if (!TryGetUInt(args, "appId", out uint appId))
                throw new ArgumentException("Parameter 'appId' must be a positive integer.");
            if (!TryGetULong(args, "itemId", out ulong itemId))
                throw new ArgumentException("Parameter 'itemId' must be a positive integer.");

            return new List<string> { "info", "--appid", appId.ToString(), "--item-id", itemId.ToString() };
        }

        private static List<string> BuildTagsArgs(JsonObject args)
        {
            if (!TryGetUInt(args, "appId", out uint appId))
                throw new ArgumentException("Parameter 'appId' must be a positive integer.");

            var cliArgs = new List<string> { "tags", "--appid", appId.ToString() };
            if (TryGetUInt(args, "pages", out uint pages))
            {
                cliArgs.Add("--pages");
                cliArgs.Add(pages.ToString());
            }
            return cliArgs;
        }

        private static CliResponse CallUploadMod(JsonObject args)
        {
            if (!TryGetUInt(args, "appId", out uint appId))
                return CliResponse.Fail("upload_workshop_mod", "INVALID_ARGS", "Parameter 'appId' must be a positive integer.");
            if (!TryGetString(args, "folder", out string folder))
                return CliResponse.Fail("upload_workshop_mod", "INVALID_ARGS", "Parameter 'folder' is required.");
            if (!TryGetString(args, "title", out string title))
                return CliResponse.Fail("upload_workshop_mod", "INVALID_ARGS", "Parameter 'title' is required.");

            string tempDescFile = null;
            try
            {
                var cliArgs = new List<string>
                {
                    "upload",
                    "--appid", appId.ToString(),
                    "--folder", folder,
                    "--title", title
                };

                if (TryGetRawString(args, "description", out string desc))
                {
                    tempDescFile = WriteTempTextFile(desc);
                    cliArgs.Add("--desc-file");
                    cliArgs.Add(tempDescFile);
                }

                if (TryGetString(args, "preview", out string preview))
                {
                    cliArgs.Add("--preview");
                    cliArgs.Add(preview);
                }

                if (TryGetString(args, "visibility", out string visibility))
                {
                    cliArgs.Add("--visibility");
                    cliArgs.Add(visibility);
                }

                if (TryGetStringList(args, "tags", out List<string> tags) && tags.Count > 0)
                {
                    cliArgs.Add("--tags");
                    cliArgs.Add(string.Join(",", tags));
                }

                if (TryGetRawString(args, "changeNote", out string note))
                {
                    cliArgs.Add("--note");
                    cliArgs.Add(note);
                }

                if (TryGetBool(args, "allowLargePreview", out bool allowLarge) && allowLarge)
                {
                    cliArgs.Add("--allow-large-preview");
                }

                return RunWorkerSubprocess("upload", cliArgs);
            }
            finally
            {
                TryDeleteFile(tempDescFile);
            }
        }

        private static CliResponse CallUpdateMod(JsonObject args)
        {
            if (!TryGetUInt(args, "appId", out uint appId))
                return CliResponse.Fail("update_workshop_mod", "INVALID_ARGS", "Parameter 'appId' must be a positive integer.");
            if (!TryGetULong(args, "itemId", out ulong itemId))
                return CliResponse.Fail("update_workshop_mod", "INVALID_ARGS", "Parameter 'itemId' must be a positive integer.");

            string tempDescFile = null;
            try
            {
                var cliArgs = new List<string>
                {
                    "update",
                    "--appid", appId.ToString(),
                    "--item-id", itemId.ToString()
                };

                if (TryGetString(args, "folder", out string folder))
                {
                    cliArgs.Add("--folder");
                    cliArgs.Add(folder);
                }

                if (TryGetRawString(args, "title", out string title))
                {
                    cliArgs.Add("--title");
                    cliArgs.Add(title);
                }

                if (TryGetRawString(args, "description", out string desc))
                {
                    tempDescFile = WriteTempTextFile(desc);
                    cliArgs.Add("--desc-file");
                    cliArgs.Add(tempDescFile);
                }

                if (TryGetString(args, "preview", out string preview))
                {
                    cliArgs.Add("--preview");
                    cliArgs.Add(preview);
                }

                if (TryGetString(args, "visibility", out string visibility))
                {
                    cliArgs.Add("--visibility");
                    cliArgs.Add(visibility);
                }

                if (TryGetBool(args, "clearTags", out bool clearTags) && clearTags)
                {
                    cliArgs.Add("--clear-tags");
                }
                else if (TryGetStringList(args, "tags", out List<string> tags))
                {
                    cliArgs.Add("--tags");
                    cliArgs.Add(string.Join(",", tags));
                }

                if (TryGetRawString(args, "changeNote", out string note))
                {
                    cliArgs.Add("--note");
                    cliArgs.Add(note);
                }

                if (TryGetBool(args, "allowLargePreview", out bool allowLarge) && allowLarge)
                {
                    cliArgs.Add("--allow-large-preview");
                }

                return RunWorkerSubprocess("update", cliArgs);
            }
            finally
            {
                TryDeleteFile(tempDescFile);
            }
        }

        private static CliResponse RunWorkerSubprocess(string commandLabel, List<string> cliArgs)
        {
            string exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
                return CliResponse.Fail(commandLabel, "SELF_PATH_MISSING", "Unable to resolve swu executable path.");

            string tempOutputFile = Path.Combine(Path.GetTempPath(), $"swu_mcp_{Guid.NewGuid():N}.json");
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = exePath,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    WorkingDirectory = AppContext.BaseDirectory,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                foreach (string arg in cliArgs)
                    startInfo.ArgumentList.Add(arg);

                startInfo.ArgumentList.Add("--json");
                startInfo.ArgumentList.Add("--quiet-stdout");
                startInfo.ArgumentList.Add("--output-file");
                startInfo.ArgumentList.Add(tempOutputFile);

                using Process process = Process.Start(startInfo);
                if (process == null)
                    return CliResponse.Fail(commandLabel, "WORKER_START_FAILED", "Failed to start isolated worker process.");

                string stderr = process.StandardError.ReadToEnd();
                _ = process.StandardOutput.ReadToEnd();
                process.WaitForExit();

                if (!string.IsNullOrWhiteSpace(stderr))
                    Console.Error.Write(stderr);

                if (File.Exists(tempOutputFile))
                {
                    string json = File.ReadAllText(tempOutputFile, Encoding.UTF8);
                    CliResponse parsed = JsonSerializer.Deserialize<CliResponse>(json, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });
                    if (parsed != null)
                        return parsed;
                }

                return CliResponse.Fail(
                    commandLabel,
                    "WORKER_NO_OUTPUT",
                    $"Worker exited with code {process.ExitCode} without writing output. {(stderr ?? string.Empty).Trim()}"
                );
            }
            catch (Exception ex)
            {
                return CliResponse.Fail(commandLabel, "WORKER_EXCEPTION", ex.Message);
            }
            finally
            {
                TryDeleteFile(tempOutputFile);
            }
        }

        private static JsonObject BuildToolsListResult()
        {
            var tools = new JsonArray
            {
                BuildTool(
                    "scan_steam_games",
                    "Scan local Steam library folders and list installed games with their AppIDs and install paths.",
                    new JsonObject(),
                    Array.Empty<string>()
                ),
                BuildTool(
                    "inspect_mod_folder",
                    "Inspect a local mod folder (file count, total size, optional xml/json metadata, preview image size vs Steam 1 MB limit, and suspicious dev/temp files). Does not require Steam to be running.",
                    new JsonObject
                    {
                        ["folder"] = Prop("string", "Absolute or relative path to the mod content folder."),
                        ["preview"] = Prop("string", "Optional path to a preview image file to inspect.")
                    },
                    new[] { "folder" }
                ),
                BuildTool(
                    "list_workshop_items",
                    "List Steam Workshop items published by the currently logged-in Steam user for a specific game AppID.",
                    new JsonObject
                    {
                        ["appId"] = Prop("integer", "Steam game AppID."),
                        ["pages"] = Prop("integer", "Number of result pages to fetch (default 1, max 10).")
                    },
                    new[] { "appId" }
                ),
                BuildTool(
                    "get_workshop_item",
                    "Get live title, full description, visibility, tags, update timestamp, and URL for a Steam Workshop item ID.",
                    new JsonObject
                    {
                        ["appId"] = Prop("integer", "Steam game AppID."),
                        ["itemId"] = Prop("string", "Steam Workshop PublishedFileId (numeric string or integer).")
                    },
                    new[] { "appId", "itemId" }
                ),
                BuildTool(
                    "list_workshop_tags",
                    "Fetch existing Workshop tags from top-voted items for a game AppID.",
                    new JsonObject
                    {
                        ["appId"] = Prop("integer", "Steam game AppID."),
                        ["pages"] = Prop("integer", "Number of pages to scan (default 2, max 5).")
                    },
                    new[] { "appId" }
                ),
                BuildTool(
                    "upload_workshop_mod",
                    "Create and upload a NEW Steam Workshop item using the local logged-in Steam client. Always inspect the folder first.",
                    new JsonObject
                    {
                        ["appId"] = Prop("integer", "Steam game AppID."),
                        ["folder"] = Prop("string", "Path to the mod content folder."),
                        ["title"] = Prop("string", "Title for the new Workshop item."),
                        ["description"] = Prop("string", "Optional description text."),
                        ["preview"] = Prop("string", "Optional preview image path (PNG/JPG/GIF/BMP, <= 1 MB recommended)."),
                        ["visibility"] = VisibilityProp("Visibility for the new item (default: private)."),
                        ["tags"] = TagsArrayProp("Optional list of Workshop tag strings."),
                        ["changeNote"] = Prop("string", "Optional initial changelog note."),
                        ["allowLargePreview"] = Prop("boolean", "Allow preview images exceeding Steam's 1 MB limit.")
                    },
                    new[] { "appId", "folder", "title" }
                ),
                BuildTool(
                    "update_workshop_mod",
                    "Incrementally update an EXISTING Steam Workshop item. Only supplied fields are modified; omitted fields stay unchanged.",
                    new JsonObject
                    {
                        ["appId"] = Prop("integer", "Steam game AppID."),
                        ["itemId"] = Prop("string", "Existing Steam Workshop PublishedFileId (numeric string or integer)."),
                        ["folder"] = Prop("string", "Optional new mod content folder to upload."),
                        ["title"] = Prop("string", "Optional new title."),
                        ["description"] = Prop("string", "Optional new description text."),
                        ["preview"] = Prop("string", "Optional new preview image path."),
                        ["visibility"] = VisibilityProp("Optional new visibility."),
                        ["tags"] = TagsArrayProp("Optional replacement list of tags."),
                        ["clearTags"] = Prop("boolean", "Set true to clear all tags on the item."),
                        ["changeNote"] = Prop("string", "Optional update changelog note."),
                        ["allowLargePreview"] = Prop("boolean", "Allow preview images exceeding Steam's 1 MB limit.")
                    },
                    new[] { "appId", "itemId" }
                )
            };

            return new JsonObject { ["tools"] = tools };
        }

        private static JsonObject BuildTool(string name, string description, JsonObject properties, string[] required)
        {
            var reqArr = new JsonArray();
            foreach (string r in required)
                reqArr.Add(r);

            var schema = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = properties
            };
            if (required.Length > 0)
                schema["required"] = reqArr;

            return new JsonObject
            {
                ["name"] = name,
                ["description"] = description,
                ["inputSchema"] = schema
            };
        }

        private static JsonObject Prop(string type, string description) => new()
        {
            ["type"] = type,
            ["description"] = description
        };

        private static JsonObject VisibilityProp(string description) => new()
        {
            ["type"] = "string",
            ["description"] = description,
            ["enum"] = new JsonArray { "private", "friends", "public", "unlisted" }
        };

        private static JsonObject TagsArrayProp(string description) => new()
        {
            ["type"] = "array",
            ["description"] = description,
            ["items"] = new JsonObject { ["type"] = "string" }
        };

        private static bool TryGetString(JsonObject obj, string key, out string value)
        {
            if (TryGetRawString(obj, key, out value) && !string.IsNullOrWhiteSpace(value))
                return true;
            value = null;
            return false;
        }

        private static bool TryGetRawString(JsonObject obj, string key, out string value)
        {
            value = null;
            if (obj == null || !obj.TryGetPropertyValue(key, out JsonNode node) || node == null)
                return false;
            if (node is JsonValue val && val.TryGetValue<string>(out string s))
            {
                value = s;
                return true;
            }
            return false;
        }

        private static bool TryGetBool(JsonObject obj, string key, out bool value)
        {
            value = false;
            if (obj == null || !obj.TryGetPropertyValue(key, out JsonNode node) || node == null)
                return false;
            if (node is JsonValue val && val.TryGetValue<bool>(out bool b))
            {
                value = b;
                return true;
            }
            return false;
        }

        private static bool TryGetUInt(JsonObject obj, string key, out uint value)
        {
            value = 0;
            if (obj == null || !obj.TryGetPropertyValue(key, out JsonNode node) || node == null)
                return false;
            if (node is JsonValue val)
            {
                if (val.TryGetValue<uint>(out uint u) && u > 0)
                {
                    value = u;
                    return true;
                }
                if (val.TryGetValue<long>(out long l) && l > 0 && l <= uint.MaxValue)
                {
                    value = (uint)l;
                    return true;
                }
                if (val.TryGetValue<string>(out string s) && uint.TryParse(s.Trim(), out uint parsed) && parsed > 0)
                {
                    value = parsed;
                    return true;
                }
            }
            return false;
        }

        private static bool TryGetULong(JsonObject obj, string key, out ulong value)
        {
            value = 0;
            if (obj == null || !obj.TryGetPropertyValue(key, out JsonNode node) || node == null)
                return false;
            if (node is JsonValue val)
            {
                if (val.TryGetValue<ulong>(out ulong u) && u > 0)
                {
                    value = u;
                    return true;
                }
                if (val.TryGetValue<long>(out long l) && l > 0)
                {
                    value = (ulong)l;
                    return true;
                }
                if (val.TryGetValue<string>(out string s) && ulong.TryParse(s.Trim(), out ulong parsed) && parsed > 0)
                {
                    value = parsed;
                    return true;
                }
            }
            return false;
        }

        private static bool TryGetStringList(JsonObject obj, string key, out List<string> values)
        {
            values = null;
            if (obj == null || !obj.TryGetPropertyValue(key, out JsonNode node) || node == null)
                return false;

            if (node is JsonArray arr)
            {
                values = arr
                    .Select(item => item is JsonValue v && v.TryGetValue<string>(out string s) ? s.Trim() : null)
                    .Where(s => !string.IsNullOrEmpty(s))
                    .ToList();
                return true;
            }

            if (node is JsonValue singleVal && singleVal.TryGetValue<string>(out string csv))
            {
                values = csv
                    .Split(new[] { ',', ';', '，' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim())
                    .Where(s => !string.IsNullOrEmpty(s))
                    .ToList();
                return true;
            }

            return false;
        }

        private static string WriteTempTextFile(string content)
        {
            string path = Path.Combine(Path.GetTempPath(), $"swu_desc_{Guid.NewGuid():N}.txt");
            File.WriteAllText(path, content ?? string.Empty, new UTF8Encoding(false));
            return path;
        }

        private static void TryDeleteFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
                // Ignore temp cleanup failure
            }
        }

        private static void WriteResult(JsonNode idNode, JsonNode result)
        {
            var envelope = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = idNode,
                ["result"] = result
            };
            Console.Out.WriteLine(envelope.ToJsonString(WorkshopJson.CompactOptions));
            Console.Out.Flush();
        }

        private static void WriteError(JsonNode idNode, int code, string message)
        {
            var envelope = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = idNode,
                ["error"] = new JsonObject
                {
                    ["code"] = code,
                    ["message"] = message
                }
            };
            Console.Out.WriteLine(envelope.ToJsonString(WorkshopJson.CompactOptions));
            Console.Out.Flush();
        }
    }
}
