using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Steamworks;
using SteamWorkshopUploader.Models;

namespace SteamWorkshopUploader.Services
{
    public static class HeadlessWorkshopClient
    {
        private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(45);
        private static readonly TimeSpan CreateItemTimeout = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan SubmitTimeout = TimeSpan.FromMinutes(15);

        public static void PrepareSteamAppId(uint appId)
        {
            string appIdText = appId.ToString();
            Environment.SetEnvironmentVariable("SteamAppId", appIdText);
            Environment.SetEnvironmentVariable("SteamGameId", appIdText);

            try
            {
                string appIdPath = Path.Combine(AppContext.BaseDirectory, "steam_appid.txt");
                File.WriteAllText(appIdPath, appIdText);
            }
            catch
            {
                // Ignore if directory is read-only; env vars are already set
            }
        }

        public static bool ParseVisibility(string value, out ERemoteStoragePublishedFileVisibility result)
        {
            result = ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPrivate;
            if (string.IsNullOrWhiteSpace(value))
                return false;

            switch (value.Trim().ToLowerInvariant())
            {
                case "public":
                    result = ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPublic;
                    return true;
                case "friends":
                case "friendsonly":
                case "friends_only":
                    result = ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityFriendsOnly;
                    return true;
                case "private":
                    result = ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPrivate;
                    return true;
                case "unlisted":
                    result = ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityUnlisted;
                    return true;
                default:
                    return false;
            }
        }

        public static string FormatVisibility(ERemoteStoragePublishedFileVisibility visibility) => visibility switch
        {
            ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPublic => "public",
            ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityFriendsOnly => "friends",
            ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPrivate => "private",
            ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityUnlisted => "unlisted",
            _ => visibility.ToString().ToLowerInvariant()
        };

        public static T RunWithSteam<T>(uint appId, Func<T> action)
        {
            if (appId == 0)
                throw new WorkshopOperationException("INVALID_APP_ID", "AppID must be a positive integer.");

            PrepareSteamAppId(appId);

            bool initialized;
            try
            {
                initialized = SteamAPI.Init();
            }
            catch (DllNotFoundException ex)
            {
                throw new WorkshopOperationException("STEAM_NATIVE_MISSING", $"Failed to load native steam_api64.dll: {ex.Message}", ex);
            }
            catch (Exception ex)
            {
                throw new WorkshopOperationException("STEAM_INIT_EXCEPTION", $"SteamAPI.Init threw an exception: {ex.Message}", ex);
            }

            if (!initialized)
            {
                throw new WorkshopOperationException(
                    "STEAM_INIT_FAILED",
                    $"Failed to initialize Steamworks for AppID {appId}. Ensure the desktop Steam client is running and signed in."
                );
            }

            try
            {
                return action();
            }
            finally
            {
                SteamAPI.Shutdown();
            }
        }

        public static List<WorkshopItemInfo> ListPublishedItems(uint appId, uint maxPages = 1)
        {
            uint pages = Math.Clamp(maxPages, 1u, 10u);
            return RunWithSteam(appId, () =>
            {
                var results = new List<WorkshopItemInfo>();
                AccountID_t accountId = SteamUser.GetSteamID().GetAccountID();
                var appIdVal = new AppId_t(appId);

                for (uint page = 1; page <= pages; page++)
                {
                    UGCQueryHandle_t handle = SteamUGC.CreateQueryUserUGCRequest(
                        accountId,
                        EUserUGCList.k_EUserUGCList_Published,
                        EUGCMatchingUGCType.k_EUGCMatchingUGCType_Items,
                        EUserUGCListSortOrder.k_EUserUGCListSortOrder_LastUpdatedDesc,
                        appIdVal,
                        appIdVal,
                        page
                    );

                    try
                    {
                        SteamUGC.SetReturnLongDescription(handle, true);
                        SteamAPICall_t call = SteamUGC.SendQueryUGCRequest(handle);
                        (SteamUGCQueryCompleted_t param, bool ioFailure) = WaitForCallResult<SteamUGCQueryCompleted_t>(call, QueryTimeout);

                        if (ioFailure || param.m_eResult != EResult.k_EResultOK)
                            throw new WorkshopOperationException("QUERY_FAILED", $"Failed to list published items: {param.m_eResult} (IOFailure={ioFailure})");

                        for (uint i = 0; i < param.m_unNumResultsReturned; i++)
                        {
                            if (SteamUGC.GetQueryUGCResult(param.m_handle, i, out SteamUGCDetails_t details))
                            {
                                List<WorkshopTagInfo> tags = ReadTagsFromQuery(param.m_handle, i, details);
                                results.Add(BuildItemInfo(details, tags));
                            }
                        }

                        if (param.m_unNumResultsReturned < 50)
                            break;
                    }
                    finally
                    {
                        if (handle != UGCQueryHandle_t.Invalid)
                            SteamUGC.ReleaseQueryUGCRequest(handle);
                    }
                }

                return results;
            });
        }

        public static WorkshopItemInfo GetItemDetails(uint appId, ulong publishedFileId)
        {
            if (publishedFileId == 0)
                throw new WorkshopOperationException("INVALID_ITEM_ID", "Item ID must be a positive integer.");

            return RunWithSteam(appId, () =>
            {
                UGCQueryHandle_t handle = SteamUGC.CreateQueryUGCDetailsRequest(new[] { new PublishedFileId_t(publishedFileId) }, 1);
                try
                {
                    SteamUGC.SetReturnLongDescription(handle, true);
                    SteamAPICall_t call = SteamUGC.SendQueryUGCRequest(handle);
                    (SteamUGCQueryCompleted_t param, bool ioFailure) = WaitForCallResult<SteamUGCQueryCompleted_t>(call, QueryTimeout);

                    if (ioFailure || param.m_eResult != EResult.k_EResultOK)
                        throw new WorkshopOperationException("QUERY_FAILED", $"Failed to query item {publishedFileId}: {param.m_eResult} (IOFailure={ioFailure})");

                    if (param.m_unNumResultsReturned == 0)
                        throw new WorkshopOperationException("ITEM_NOT_FOUND", $"Workshop item {publishedFileId} was not found.");

                    if (!SteamUGC.GetQueryUGCResult(param.m_handle, 0, out SteamUGCDetails_t details))
                        throw new WorkshopOperationException("QUERY_FAILED", $"Failed to read query result for item {publishedFileId}.");

                    if (details.m_eResult != EResult.k_EResultOK)
                        throw new WorkshopOperationException("ITEM_ERROR", $"Steam returned {details.m_eResult} for item {publishedFileId}.");

                    List<WorkshopTagInfo> tags = ReadTagsFromQuery(param.m_handle, 0, details);
                    return BuildItemInfo(details, tags);
                }
                finally
                {
                    if (handle != UGCQueryHandle_t.Invalid)
                        SteamUGC.ReleaseQueryUGCRequest(handle);
                }
            });
        }

        public static List<WorkshopTagInfo> FetchWorkshopTags(uint appId, uint maxPages = 2)
        {
            uint pages = Math.Clamp(maxPages, 1u, 5u);
            return RunWithSteam(appId, () =>
            {
                var knownTags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var appIdVal = new AppId_t(appId);

                for (uint page = 1; page <= pages; page++)
                {
                    UGCQueryHandle_t handle = SteamUGC.CreateQueryAllUGCRequest(
                        EUGCQuery.k_EUGCQuery_RankedByVote,
                        EUGCMatchingUGCType.k_EUGCMatchingUGCType_Items,
                        appIdVal,
                        appIdVal,
                        page
                    );

                    try
                    {
                        SteamAPICall_t call = SteamUGC.SendQueryUGCRequest(handle);
                        (SteamUGCQueryCompleted_t param, bool ioFailure) = WaitForCallResult<SteamUGCQueryCompleted_t>(call, QueryTimeout);

                        if (ioFailure || param.m_eResult != EResult.k_EResultOK)
                            throw new WorkshopOperationException("QUERY_FAILED", $"Failed to fetch Workshop tags: {param.m_eResult} (IOFailure={ioFailure})");

                        for (uint i = 0; i < param.m_unNumResultsReturned; i++)
                        {
                            if (SteamUGC.GetQueryUGCResult(param.m_handle, i, out SteamUGCDetails_t details))
                            {
                                foreach (WorkshopTagInfo tag in ReadTagsFromQuery(param.m_handle, i, details))
                                {
                                    if (!knownTags.TryGetValue(tag.Tag, out string existing)
                                        || string.Equals(existing, tag.Tag, StringComparison.OrdinalIgnoreCase))
                                    {
                                        knownTags[tag.Tag] = string.IsNullOrWhiteSpace(tag.DisplayName) ? tag.Tag : tag.DisplayName;
                                    }
                                }
                            }
                        }

                        if (param.m_unNumResultsReturned < 50)
                            break;
                    }
                    finally
                    {
                        if (handle != UGCQueryHandle_t.Invalid)
                            SteamUGC.ReleaseQueryUGCRequest(handle);
                    }
                }

                return knownTags
                    .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(kv => new WorkshopTagInfo { Tag = kv.Key, DisplayName = kv.Value })
                    .ToList();
            });
        }

        public static WorkshopPublishResult UploadNewMod(UploadModRequest req, Action<string> logStderr = null)
        {
            if (req == null)
                throw new WorkshopOperationException("INVALID_REQUEST", "Upload request cannot be null.");

            if (string.IsNullOrWhiteSpace(req.Title))
                throw new WorkshopOperationException("MISSING_TITLE", "A title is required when uploading a new Workshop item.");

            string fullFolder = ValidateContentFolder(req.Folder);
            string fullPreview = ValidatePreviewFile(req.PreviewFile, req.AllowLargePreview);

            if (!ParseVisibility(req.Visibility ?? "private", out ERemoteStoragePublishedFileVisibility visibility))
                throw new WorkshopOperationException("INVALID_VISIBILITY", $"Invalid visibility '{req.Visibility}'. Use private, friends, public, or unlisted.");

            return RunWithSteam(req.AppId, () =>
            {
                logStderr?.Invoke($"Creating new Workshop item for AppID {req.AppId}...");
                SteamAPICall_t createCall = SteamUGC.CreateItem(new AppId_t(req.AppId), EWorkshopFileType.k_EWorkshopFileTypeCommunity);
                (CreateItemResult_t createResult, bool createIoFail) = WaitForCallResult<CreateItemResult_t>(createCall, CreateItemTimeout);

                if (createIoFail || createResult.m_eResult != EResult.k_EResultOK)
                    throw new WorkshopOperationException("CREATE_FAILED", $"CreateItem failed: {createResult.m_eResult} (IOFailure={createIoFail})");

                PublishedFileId_t newId = createResult.m_nPublishedFileId;
                bool needsAgreement = createResult.m_bUserNeedsToAcceptWorkshopLegalAgreement;
                logStderr?.Invoke($"Created Workshop item ID {newId.m_PublishedFileId}. Submitting content...");

                var updatedFields = new List<string> { "content", "title", "visibility" };
                UGCUpdateHandle_t updateHandle = SteamUGC.StartItemUpdate(new AppId_t(req.AppId), newId);
                if (updateHandle == UGCUpdateHandle_t.Invalid)
                    throw new WorkshopOperationException("UPDATE_HANDLE_INVALID", "StartItemUpdate returned an invalid handle.");

                if (!SteamUGC.SetItemContent(updateHandle, fullFolder))
                    throw new WorkshopOperationException("SET_CONTENT_FAILED", $"SetItemContent failed for folder: {fullFolder}");

                SteamUGC.SetItemTitle(updateHandle, req.Title.Trim());
                SteamUGC.SetItemVisibility(updateHandle, visibility);

                if (req.Description != null)
                {
                    SteamUGC.SetItemDescription(updateHandle, req.Description);
                    updatedFields.Add("description");
                }

                if (!string.IsNullOrEmpty(fullPreview))
                {
                    SteamUGC.SetItemPreview(updateHandle, fullPreview);
                    updatedFields.Add("preview");
                }

                if (req.Tags != null && req.Tags.Count > 0)
                {
                    List<string> cleanTags = req.Tags.Select(t => t?.Trim()).Where(t => !string.IsNullOrEmpty(t)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    SteamUGC.SetItemTags(updateHandle, cleanTags, false);
                    updatedFields.Add("tags");
                }

                SubmitItemUpdateResult_t submitResult = SubmitAndWait(updateHandle, req.ChangeNote ?? string.Empty, logStderr);
                needsAgreement |= submitResult.m_bUserNeedsToAcceptWorkshopLegalAgreement;
                ulong finalId = submitResult.m_nPublishedFileId.m_PublishedFileId != 0
                    ? submitResult.m_nPublishedFileId.m_PublishedFileId
                    : newId.m_PublishedFileId;

                return new WorkshopPublishResult
                {
                    Action = "upload",
                    AppId = req.AppId,
                    PublishedFileId = finalId,
                    Url = $"https://steamcommunity.com/sharedfiles/filedetails/?id={finalId}",
                    NeedsLegalAgreement = needsAgreement,
                    ContentFolder = fullFolder,
                    UpdatedFields = updatedFields
                };
            });
        }

        public static WorkshopPublishResult UpdateExistingMod(UpdateModRequest req, Action<string> logStderr = null)
        {
            if (req == null)
                throw new WorkshopOperationException("INVALID_REQUEST", "Update request cannot be null.");

            if (req.ItemId == 0)
                throw new WorkshopOperationException("INVALID_ITEM_ID", "Item ID must be a positive integer.");

            bool hasFolder = !string.IsNullOrWhiteSpace(req.Folder);
            bool hasTitle = req.Title != null;
            bool hasDesc = req.Description != null;
            bool hasPreview = !string.IsNullOrWhiteSpace(req.PreviewFile);
            bool hasVisibility = req.Visibility != null;
            bool hasTags = req.ClearTags || req.Tags != null;

            if (!hasFolder && !hasTitle && !hasDesc && !hasPreview && !hasVisibility && !hasTags)
            {
                throw new WorkshopOperationException(
                    "NOTHING_TO_UPDATE",
                    "Specify at least one field to update (folder, title, description, preview, visibility, tags, or clearTags)."
                );
            }

            string fullFolder = hasFolder ? ValidateContentFolder(req.Folder) : null;
            string fullPreview = hasPreview ? ValidatePreviewFile(req.PreviewFile, req.AllowLargePreview) : null;
            ERemoteStoragePublishedFileVisibility visibility = default;

            if (hasVisibility && !ParseVisibility(req.Visibility, out visibility))
                throw new WorkshopOperationException("INVALID_VISIBILITY", $"Invalid visibility '{req.Visibility}'. Use private, friends, public, or unlisted.");

            return RunWithSteam(req.AppId, () =>
            {
                var updatedFields = new List<string>();
                var publishedId = new PublishedFileId_t(req.ItemId);

                UGCUpdateHandle_t updateHandle = SteamUGC.StartItemUpdate(new AppId_t(req.AppId), publishedId);
                if (updateHandle == UGCUpdateHandle_t.Invalid)
                    throw new WorkshopOperationException("UPDATE_HANDLE_INVALID", "StartItemUpdate returned an invalid handle.");

                if (hasFolder)
                {
                    if (!SteamUGC.SetItemContent(updateHandle, fullFolder))
                        throw new WorkshopOperationException("SET_CONTENT_FAILED", $"SetItemContent failed for folder: {fullFolder}");
                    updatedFields.Add("content");
                }

                if (hasTitle)
                {
                    if (string.IsNullOrWhiteSpace(req.Title))
                        throw new WorkshopOperationException("MISSING_TITLE", "Title cannot be empty when specified.");
                    SteamUGC.SetItemTitle(updateHandle, req.Title.Trim());
                    updatedFields.Add("title");
                }

                if (hasDesc)
                {
                    SteamUGC.SetItemDescription(updateHandle, req.Description);
                    updatedFields.Add("description");
                }

                if (hasPreview)
                {
                    SteamUGC.SetItemPreview(updateHandle, fullPreview);
                    updatedFields.Add("preview");
                }

                if (hasVisibility)
                {
                    SteamUGC.SetItemVisibility(updateHandle, visibility);
                    updatedFields.Add("visibility");
                }

                if (req.ClearTags)
                {
                    SteamUGC.SetItemTags(updateHandle, Array.Empty<string>(), false);
                    updatedFields.Add("tags");
                }
                else if (req.Tags != null)
                {
                    List<string> cleanTags = req.Tags.Select(t => t?.Trim()).Where(t => !string.IsNullOrEmpty(t)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    SteamUGC.SetItemTags(updateHandle, cleanTags, false);
                    updatedFields.Add("tags");
                }

                logStderr?.Invoke($"Updating Workshop item {req.ItemId} (fields: {string.Join(", ", updatedFields)})...");
                SubmitItemUpdateResult_t submitResult = SubmitAndWait(updateHandle, req.ChangeNote ?? string.Empty, logStderr);
                ulong finalId = submitResult.m_nPublishedFileId.m_PublishedFileId != 0
                    ? submitResult.m_nPublishedFileId.m_PublishedFileId
                    : req.ItemId;

                return new WorkshopPublishResult
                {
                    Action = "update",
                    AppId = req.AppId,
                    PublishedFileId = finalId,
                    Url = $"https://steamcommunity.com/sharedfiles/filedetails/?id={finalId}",
                    NeedsLegalAgreement = submitResult.m_bUserNeedsToAcceptWorkshopLegalAgreement,
                    ContentFolder = fullFolder,
                    UpdatedFields = updatedFields
                };
            });
        }

        private static string ValidateContentFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
                throw new WorkshopOperationException("INVALID_FOLDER", "Content folder path is required.");

            string fullPath = Path.GetFullPath(folder.Trim());
            ModFolderReport report = ModFolderInspector.InspectFolder(fullPath);
            if (!report.Exists)
                throw new WorkshopOperationException("FOLDER_NOT_FOUND", $"Content folder does not exist: {fullPath}");
            if (report.FileCount == 0)
                throw new WorkshopOperationException("FOLDER_EMPTY", $"Content folder is empty: {fullPath}");

            return fullPath;
        }

        private static string ValidatePreviewFile(string previewFile, bool allowLargePreview)
        {
            if (string.IsNullOrWhiteSpace(previewFile))
                return null;

            string fullPath = Path.GetFullPath(previewFile.Trim());
            PreviewFileReport report = ModFolderInspector.InspectPreview(fullPath);
            if (!report.Exists)
                throw new WorkshopOperationException("PREVIEW_NOT_FOUND", $"Preview file does not exist: {fullPath}");
            if (report.ExceedsSteamLimit && !allowLargePreview)
            {
                throw new WorkshopOperationException(
                    "PREVIEW_TOO_LARGE",
                    $"Preview image is {report.FileSizeFormatted}, exceeding Steam's 1 MB limit. Compress it or pass --allow-large-preview."
                );
            }

            return fullPath;
        }

        private static SubmitItemUpdateResult_t SubmitAndWait(UGCUpdateHandle_t updateHandle, string changeNote, Action<string> logStderr)
        {
            SteamAPICall_t submitCall = SteamUGC.SubmitItemUpdate(updateHandle, changeNote);
            int lastLoggedPct = -1;
            EItemUpdateStatus lastStatus = EItemUpdateStatus.k_EItemUpdateStatusInvalid;

            (SubmitItemUpdateResult_t result, bool ioFailure) = WaitForCallResult<SubmitItemUpdateResult_t>(
                submitCall,
                SubmitTimeout,
                () =>
                {
                    if (logStderr == null)
                        return;

                    EItemUpdateStatus status = SteamUGC.GetItemUpdateProgress(updateHandle, out ulong processed, out ulong total);
                    int pct = total > 0 ? (int)Math.Min(100, Math.Round(processed * 100.0 / total)) : 0;
                    if (status != lastStatus || pct >= lastLoggedPct + 10)
                    {
                        lastStatus = status;
                        lastLoggedPct = pct;
                        logStderr($"[{status}] {pct}%");
                    }
                }
            );

            if (ioFailure || result.m_eResult != EResult.k_EResultOK)
                throw new WorkshopOperationException("SUBMIT_FAILED", $"SubmitItemUpdate failed: {result.m_eResult} (IOFailure={ioFailure})");

            return result;
        }

        private static (T Result, bool IOFailure) WaitForCallResult<T>(SteamAPICall_t call, TimeSpan timeout, Action onTick = null)
            where T : struct, ISteamCallbackIdentity
        {
            if (call == SteamAPICall_t.Invalid)
                throw new WorkshopOperationException("INVALID_API_CALL", "Steam API call returned an invalid handle.");

            bool done = false;
            bool ioFailure = false;
            T captured = default;

            using var callResult = CallResult<T>.Create((param, fail) =>
            {
                captured = param;
                ioFailure = fail;
                done = true;
            });
            callResult.Set(call);

            var sw = Stopwatch.StartNew();
            while (!done)
            {
                SteamAPI.RunCallbacks();
                onTick?.Invoke();

                if (sw.Elapsed > timeout)
                    throw new WorkshopOperationException("TIMEOUT", $"Timed out waiting for Steam callback {typeof(T).Name} after {timeout.TotalSeconds:0}s.");

                if (!done)
                    Thread.Sleep(30);
            }

            return (captured, ioFailure);
        }

        private static WorkshopItemInfo BuildItemInfo(SteamUGCDetails_t details, List<WorkshopTagInfo> tags)
        {
            string updatedIso = details.m_rtimeUpdated > 0
                ? DateTimeOffset.FromUnixTimeSeconds(details.m_rtimeUpdated).ToString("O")
                : string.Empty;
            ulong id = details.m_nPublishedFileId.m_PublishedFileId;

            return new WorkshopItemInfo
            {
                Id = id,
                Title = details.m_rgchTitle ?? string.Empty,
                Description = details.m_rgchDescription ?? string.Empty,
                Visibility = FormatVisibility(details.m_eVisibility),
                Tags = tags.Select(t => t.Tag).ToList(),
                TimeUpdated = details.m_rtimeUpdated,
                UpdatedAtIso = updatedIso,
                Url = $"https://steamcommunity.com/sharedfiles/filedetails/?id={id}"
            };
        }

        public static List<WorkshopTagInfo> ReadTagsFromQuery(UGCQueryHandle_t handle, uint itemIndex, SteamUGCDetails_t details)
        {
            var result = new List<WorkshopTagInfo>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            uint tagCount = SteamUGC.GetQueryUGCNumTags(handle, itemIndex);
            for (uint t = 0; t < tagCount; t++)
            {
                if (SteamUGC.GetQueryUGCTag(handle, itemIndex, t, out string tagName, 256)
                    && !string.IsNullOrWhiteSpace(tagName))
                {
                    string cleanTag = tagName.Trim();
                    string display = SteamUGC.GetQueryUGCTagDisplayName(handle, itemIndex, t, out string disp, 256) && !string.IsNullOrWhiteSpace(disp)
                        ? disp.Trim()
                        : cleanTag;

                    if (seen.Add(cleanTag))
                    {
                        result.Add(new WorkshopTagInfo { Tag = cleanTag, DisplayName = display });
                    }
                }
            }

            if (result.Count == 0 && !string.IsNullOrWhiteSpace(details.m_rgchTags))
            {
                foreach (string raw in details.m_rgchTags.Split(','))
                {
                    string clean = raw.Trim();
                    if (!string.IsNullOrEmpty(clean) && seen.Add(clean))
                    {
                        result.Add(new WorkshopTagInfo { Tag = clean, DisplayName = clean });
                    }
                }
            }

            return result;
        }
    }
}
