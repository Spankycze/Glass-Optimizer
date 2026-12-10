using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class AiCloudProfileService
{
    internal static async Task<string> RunCloudAuthEpochSmokeAsync()
    {
        return await RunCloudAuthEpochSmokeAsyncPhase();
    }

    public static Task<int> RestoreNowAsync(CancellationToken token = default) =>
        Task.FromResult(0);

    private static async Task<int> RestoreDisabledCoreAsync(CancellationToken token = default)
    {
        long authEpoch = GoogleDriveOAuthService.ReadSessionEpoch();
        string? accessToken = await GoogleDriveOAuthService.GetAccessTokenAsync(token).ConfigureAwait(false);
        if (!IsCloudAuthEpochCurrent(authEpoch, GoogleDriveOAuthService.ReadSessionEpoch()) ||
            string.IsNullOrWhiteSpace(accessToken))
            return 0;

        string? fileId = await FindFileIdAsync(accessToken, token).ConfigureAwait(false);
        if (!IsCloudAuthEpochCurrent(authEpoch, GoogleDriveOAuthService.ReadSessionEpoch()) ||
            string.IsNullOrWhiteSpace(fileId))
            return 0;

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"https://www.googleapis.com/drive/v3/files/{Uri.EscapeDataString(fileId)}?alt=media");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await RestoreDisabledCoreAsyncPhase(token, authEpoch, request);
    }

    private static async Task<string?> FindFileIdAsync(string accessToken, CancellationToken token)
    {
        string? rootId = await FindFolderIdAsync(accessToken, RootFolderName, null, token).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(rootId)) return null;

        string? aiId = await FindFolderIdAsync(accessToken, AiFolderName, rootId, token).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(aiId)) return null;

        string escapedName = FileName.Replace("'", "\'");
        string query = Uri.EscapeDataString(
            $"name='{escapedName}' and '{aiId}' in parents and trashed=false");
        string url = "https://www.googleapis.com/drive/v3/files?fields=files(id,name)&q=" + query;

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using HttpResponseMessage response = await Http.SendAsync(request, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;

        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        JsonElement files = doc.RootElement.GetProperty("files");
        return files.GetArrayLength() == 0 ? null : files[0].GetProperty("id").GetString();
    }

    private static async Task<string?> CreateFileAsync(string accessToken, CancellationToken token)
    {
        string? rootId = await EnsureFolderAsync(accessToken, RootFolderName, null, token).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(rootId)) return null;

        string? aiId = await EnsureFolderAsync(accessToken, AiFolderName, rootId, token).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(aiId)) return null;

        using HttpContent content = JsonContent.Create(new { name = FileName, parents = new[] { aiId } });
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/drive/v3/files?fields=id");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Content = content;
        using HttpResponseMessage response = await Http.SendAsync(request, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;

        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        return doc.RootElement.GetProperty("id").GetString();
    }

    private static async Task<string?> EnsureFolderAsync(
        string accessToken,
        string name,
        string? parentId,
        CancellationToken token)
    {
        string? existing = await FindFolderIdAsync(accessToken, name, parentId, token).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(existing)) return existing;

        object metadata = string.IsNullOrWhiteSpace(parentId)
            ? new { name, mimeType = "application/vnd.google-apps.folder" }
            : new { name, mimeType = "application/vnd.google-apps.folder", parents = new[] { parentId } };

        using HttpContent content = JsonContent.Create(metadata);
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/drive/v3/files?fields=id");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Content = content;
        using HttpResponseMessage response = await Http.SendAsync(request, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;

        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        return doc.RootElement.GetProperty("id").GetString();
    }

    private static async Task<string?> FindFolderIdAsync(
        string accessToken,
        string name,
        string? parentId,
        CancellationToken token)
    {
        string escapedName = name.Replace("'", "\'");
        string parentFilter = string.IsNullOrWhiteSpace(parentId) ? string.Empty : $" and '{parentId}' in parents";
        string query = Uri.EscapeDataString(
            $"name='{escapedName}' and mimeType='application/vnd.google-apps.folder' and trashed=false{parentFilter}");
        string url = "https://www.googleapis.com/drive/v3/files?fields=files(id,name)&q=" + query;

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using HttpResponseMessage response = await Http.SendAsync(request, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;

        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        JsonElement files = doc.RootElement.GetProperty("files");
        return files.GetArrayLength() == 0 ? null : files[0].GetProperty("id").GetString();
    }

    private static AiCloudLocalStatus ReadLocalStatus()
    {
        return ReadLocalStatusPhase();
    }

    private static void WriteLocalStatus(DateTime? syncUtc, int itemCount, string error)
    {
        lock (StatusGate)
        {
            try
            {
                Directory.CreateDirectory(StateDir);
                var status = new AiCloudLocalStatus(syncUtc, itemCount, error);
                AtomicFileService.WriteText(StatusPath, JsonSerializer.Serialize(status));
                CachedLocalStatus = status;
                CachedLocalStatusWriteUtc = File.GetLastWriteTimeUtc(StatusPath);
            }
            catch (IOException ex)
            {
                LogService.Error("ai-cloud", "Cloud status persistence failed", ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                LogService.Error("ai-cloud", "Cloud status persistence denied", ex);
            }
            catch (System.Security.SecurityException ex)
            {
                LogService.Error("ai-cloud", "Cloud status persistence denied", ex);
            }
        }
    }
}
