using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SteamWorkshopUploader.Models
{
    public static class WorkshopJson
    {
        public static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public static readonly JsonSerializerOptions CompactOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
    }

    public sealed class WorkshopItemInfo
    {
        public ulong Id { get; init; }
        public string Title { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public string Visibility { get; init; } = "private";
        public List<string> Tags { get; init; } = new();
        public uint TimeUpdated { get; init; }
        public string UpdatedAtIso { get; init; } = string.Empty;
        public string Url { get; init; } = string.Empty;
    }

    public sealed class WorkshopTagInfo
    {
        public string Tag { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
    }

    public sealed class UploadModRequest
    {
        public uint AppId { get; init; }
        public string Folder { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Description { get; init; }
        public string PreviewFile { get; init; }
        public string Visibility { get; init; } = "private";
        public List<string> Tags { get; init; } = new();
        public string ChangeNote { get; init; }
        public bool AllowLargePreview { get; init; }
    }

    public sealed class UpdateModRequest
    {
        public uint AppId { get; init; }
        public ulong ItemId { get; init; }
        public string Folder { get; init; }
        public string Title { get; init; }
        public string Description { get; init; }
        public string PreviewFile { get; init; }
        public string Visibility { get; init; }
        public List<string> Tags { get; init; }
        public bool ClearTags { get; init; }
        public string ChangeNote { get; init; }
        public bool AllowLargePreview { get; init; }
    }

    public sealed class WorkshopPublishResult
    {
        public string Action { get; init; } = string.Empty;
        public uint AppId { get; init; }
        public ulong PublishedFileId { get; init; }
        public string Url { get; init; } = string.Empty;
        public bool NeedsLegalAgreement { get; init; }
        public string ContentFolder { get; init; }
        public List<string> UpdatedFields { get; init; } = new();
    }

    public sealed class CliResponse
    {
        public bool Ok { get; init; }
        public string Command { get; init; } = string.Empty;
        public string ErrorCode { get; init; }
        public string Error { get; init; }
        public object Data { get; init; }

        public static CliResponse Success(string command, object data) => new()
        {
            Ok = true,
            Command = command,
            Data = data
        };

        public static CliResponse Fail(string command, string errorCode, string error) => new()
        {
            Ok = false,
            Command = command,
            ErrorCode = errorCode,
            Error = error
        };
    }

    public sealed class WorkshopOperationException : Exception
    {
        public string ErrorCode { get; }

        public WorkshopOperationException(string errorCode, string message, Exception innerException = null)
            : base(message, innerException)
        {
            ErrorCode = errorCode;
        }
    }
}
