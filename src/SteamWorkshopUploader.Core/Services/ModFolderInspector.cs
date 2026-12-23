using System;
using System.Collections.Generic;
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
        public string TotalSizeFormatted { get; init; } = "0 B";
        public ModMetadata Metadata { get; init; }
        public string AutoPreviewPath { get; init; } = string.Empty;
        public List<string> SuspiciousFiles { get; init; } = new();
    }

    public sealed class PreviewFileReport
    {
        public bool Exists { get; init; }
        public long FileBytes { get; init; }
        public string FileSizeFormatted { get; init; } = "0 B";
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
                TotalSizeFormatted = FormatBytes(totalBytes),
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

            long size;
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
                valid = TryReadImageDimensions(bytes, out width, out height);
            }
            catch
            {
                valid = false;
            }

            return new PreviewFileReport
            {
                Exists = true,
                FileBytes = size,
                FileSizeFormatted = FormatBytes(size),
                Width = width,
                Height = height,
                ExceedsSteamLimit = size > MaxSteamPreviewBytes,
                IsValidImage = valid
            };
        }

        public static bool TryReadImageDimensions(byte[] data, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (data == null || data.Length < 10)
                return false;

            // PNG: 8-byte signature + IHDR chunk (length, 'IHDR', width BE32, height BE32)
            if (data.Length >= 24
                && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47
                && data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A)
            {
                width = ReadBigEndianInt32(data, 16);
                height = ReadBigEndianInt32(data, 20);
                return width > 0 && height > 0;
            }

            // GIF: 'GIF87a' or 'GIF89a', width LE16 at 6, height LE16 at 8
            if (data.Length >= 10
                && data[0] == 0x47 && data[1] == 0x49 && data[2] == 0x46 && data[3] == 0x38
                && (data[4] == 0x37 || data[4] == 0x39) && data[5] == 0x61)
            {
                width = ReadLittleEndianUInt16(data, 6);
                height = ReadLittleEndianUInt16(data, 8);
                return width > 0 && height > 0;
            }

            // BMP: 'BM', BITMAPINFOHEADER/V4/V5 width LE32 at 18, height LE32 at 22
            if (data.Length >= 26 && data[0] == 0x42 && data[1] == 0x4D)
            {
                width = Math.Abs(ReadLittleEndianInt32(data, 18));
                height = Math.Abs(ReadLittleEndianInt32(data, 22));
                return width > 0 && height > 0;
            }

            // JPEG: SOI (FF D8), scan segments for SOF0..SOF15 (excluding DHT=C4, JPG=C8, DAC=CC)
            if (data.Length >= 4 && data[0] == 0xFF && data[1] == 0xD8)
            {
                int i = 2;
                while (i + 3 < data.Length)
                {
                    if (data[i] != 0xFF)
                    {
                        i++;
                        continue;
                    }

                    while (i < data.Length && data[i] == 0xFF)
                        i++;

                    if (i >= data.Length)
                        break;

                    byte marker = data[i++];

                    // Standalone markers without length
                    if (marker == 0xD8 || marker == 0xD9 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
                        continue;

                    if (marker == 0xDA) // Start of Scan
                        break;

                    if (i + 1 >= data.Length)
                        break;

                    int segLength = ReadBigEndianUInt16(data, i);
                    if (segLength < 2 || i + segLength > data.Length)
                        break;

                    if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                    {
                        if (i + 6 < data.Length)
                        {
                            height = ReadBigEndianUInt16(data, i + 3);
                            width = ReadBigEndianUInt16(data, i + 5);
                            return width > 0 && height > 0;
                        }
                        break;
                    }

                    i += segLength;
                }
            }

            return false;
        }

        private static int ReadBigEndianUInt16(byte[] data, int offset) =>
            (data[offset] << 8) | data[offset + 1];

        private static int ReadBigEndianInt32(byte[] data, int offset) =>
            (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];

        private static int ReadLittleEndianUInt16(byte[] data, int offset) =>
            data[offset] | (data[offset + 1] << 8);

        private static int ReadLittleEndianInt32(byte[] data, int offset) =>
            data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24);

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
