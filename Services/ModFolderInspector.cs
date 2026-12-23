using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;

namespace SteamWorkshopUploader.Services
{
    public sealed class ModMetadata
    {
        public string SourceFile { get; init; } = string.Empty;
        public string Id { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Version { get; init; } = string.Empty;
        public string Author { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
    }

    public sealed class ModFolderReport
    {
        public bool Exists { get; init; }
        public int FileCount { get; init; }
        public long TotalBytes { get; init; }
        public ModMetadata Metadata { get; init; }
        public string AutoPreviewPath { get; init; } = string.Empty;
        public List<string> SuspiciousFiles { get; init; } = new();
    }

    public sealed class PreviewFileReport
    {
        public bool Exists { get; init; }
        public long FileBytes { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
        public bool ExceedsSteamLimit { get; init; }
        public bool IsValidImage { get; init; }
    }

    public static class ModFolderInspector
    {
        public const long MaxSteamPreviewBytes = 1024L * 1024L; // 1 MB

        private static readonly string[] SuspiciousExtensions =
        {
            ".cs", ".csproj", ".sln", ".pdb", ".vdf", ".user", ".suo", ".tmp"
        };

        private static readonly string[] SuspiciousDirectories =
        {
            ".git", ".vs", "obj", "node_modules"
        };

        private static readonly string[] PreviewCandidates =
        {
            "preview.png",
            "preview.jpg",
            "preview.jpeg",
            "thumbnail.png",
            "thumbnail.jpg",
            "icon.png",
            Path.Combine("About", "Preview.png"),
            Path.Combine("About", "Preview.jpg")
        };

        private static readonly string[] JsonMetadataCandidates =
        {
            "manifest.json",
            "mod.json",
            "info.json",
            "modinfo.json"
        };

        public static ModFolderReport InspectFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                return new ModFolderReport { Exists = false };
            }

            string[] allFiles = Directory.GetFiles(folder, "*", SearchOption.AllDirectories);
            long totalBytes = 0;
            var suspicious = new List<string>();

            foreach (string filePath in allFiles)
            {
                try
                {
                    totalBytes += new FileInfo(filePath).Length;
                }
                catch
                {
                    // Ignore inaccessible file size
                }

                string relPath = Path.GetRelativePath(folder, filePath);
                if (IsSuspiciousFile(relPath))
                {
                    suspicious.Add(relPath);
                }
            }

            return new ModFolderReport
            {
                Exists = true,
                FileCount = allFiles.Length,
                TotalBytes = totalBytes,
                Metadata = TryReadMetadata(folder),
                AutoPreviewPath = FindAutoPreview(folder),
                SuspiciousFiles = suspicious
            };
        }

        public static PreviewFileReport InspectPreview(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return new PreviewFileReport { Exists = false };
            }

            long size = 0;
            try
            {
                size = new FileInfo(path).Length;
            }
            catch
            {
                return new PreviewFileReport { Exists = false };
            }

            int width = 0;
            int height = 0;
            bool valid = false;

            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                using var ms = new MemoryStream(bytes);
                using var img = Image.FromStream(ms);
                width = img.Width;
                height = img.Height;
                valid = true;
            }
            catch
            {
                valid = false;
            }

            return new PreviewFileReport
            {
                Exists = true,
                FileBytes = size,
                Width = width,
                Height = height,
                ExceedsSteamLimit = size > MaxSteamPreviewBytes,
                IsValidImage = valid
            };
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 0)
                bytes = 0;

            string[] units = { "B", "KB", "MB", "GB" };
            double value = bytes;
            int unitIndex = 0;
            while (value >= 1024 && unitIndex < units.Length - 1)
            {
                value /= 1024;
                unitIndex++;
            }

            return unitIndex == 0 ? $"{value:0} {units[unitIndex]}" : $"{value:0.##} {units[unitIndex]}";
        }

        private static bool IsSuspiciousFile(string relativePath)
        {
            string ext = Path.GetExtension(relativePath);
            if (!string.IsNullOrEmpty(ext) && SuspiciousExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                return true;

            string[] segments = relativePath.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segments.Length - 1; i++)
            {
                if (SuspiciousDirectories.Contains(segments[i], StringComparer.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static string FindAutoPreview(string folder)
        {
            foreach (string relative in PreviewCandidates)
            {
                string full = Path.Combine(folder, relative);
                if (File.Exists(full))
                    return full;
            }

            return string.Empty;
        }

        private static ModMetadata TryReadMetadata(string folder)
        {
            string manifestXml = Path.Combine(folder, "manifest.xml");
            if (File.Exists(manifestXml))
            {
                ModMetadata meta = TryParseXmlMetadata(manifestXml, "manifest.xml",
                    idKeys: new[] { "ID", "Id" },
                    nameKeys: new[] { "Name" },
                    versionKeys: new[] { "ModVersion", "Version" },
                    authorKeys: new[] { "Author" },
                    descKeys: new[] { "Description" });
                if (meta != null)
                    return meta;
            }

            string aboutXml = Path.Combine(folder, "About", "About.xml");
            if (File.Exists(aboutXml))
            {
                ModMetadata meta = TryParseXmlMetadata(aboutXml, @"About\About.xml",
                    idKeys: new[] { "packageId" },
                    nameKeys: new[] { "name" },
                    versionKeys: new[] { "modVersion", "version" },
                    authorKeys: new[] { "author" },
                    descKeys: new[] { "description" });
                if (meta != null)
                    return meta;
            }

            foreach (string fileName in JsonMetadataCandidates)
            {
                string jsonPath = Path.Combine(folder, fileName);
                if (File.Exists(jsonPath))
                {
                    ModMetadata meta = TryParseJsonMetadata(jsonPath, fileName);
                    if (meta != null)
                        return meta;
                }
            }

            return null;
        }

        private static ModMetadata TryParseXmlMetadata(
            string path,
            string sourceFile,
            string[] idKeys,
            string[] nameKeys,
            string[] versionKeys,
            string[] authorKeys,
            string[] descKeys)
        {
            try
            {
                XDocument doc = XDocument.Load(path);
                XElement root = doc.Root;
                if (root == null)
                    return null;

                return new ModMetadata
                {
                    SourceFile = sourceFile,
                    Id = GetXmlValue(root, idKeys),
                    Name = GetXmlValue(root, nameKeys),
                    Version = GetXmlValue(root, versionKeys),
                    Author = GetXmlValue(root, authorKeys),
                    Description = GetXmlValue(root, descKeys)
                };
            }
            catch
            {
                return null;
            }
        }

        private static string GetXmlValue(XElement root, string[] keys)
        {
            foreach (string key in keys)
            {
                XElement el = root.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, key, StringComparison.OrdinalIgnoreCase));
                if (el != null && !string.IsNullOrWhiteSpace(el.Value))
                    return el.Value.Trim();
            }

            return string.Empty;
        }

        private static ModMetadata TryParseJsonMetadata(string path, string sourceFile)
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    return null;

                JsonElement root = doc.RootElement;
                return new ModMetadata
                {
                    SourceFile = sourceFile,
                    Id = GetJsonString(root, "id", "guid"),
                    Name = GetJsonString(root, "name", "title"),
                    Version = GetJsonString(root, "version", "version_number"),
                    Author = GetJsonString(root, "author"),
                    Description = GetJsonString(root, "description")
                };
            }
            catch
            {
                return null;
            }
        }

        private static string GetJsonString(JsonElement root, params string[] keys)
        {
            foreach (string key in keys)
            {
                foreach (JsonProperty prop in root.EnumerateObject())
                {
                    if (string.Equals(prop.Name, key, StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.String)
                    {
                        string val = prop.Value.GetString();
                        if (!string.IsNullOrWhiteSpace(val))
                            return val.Trim();
                    }
                }
            }

            return string.Empty;
        }
    }
}
