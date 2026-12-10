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

public sealed record AiCloudProfileStatus(
    bool Available,
    string Provider,
    string Location,
    DateTime? LastSyncUtc,
    int ItemCount,
    string LastError);

internal sealed record AiCloudProfileEnvelope(
    int SchemaVersion,
    DateTime UpdatedUtc,
    AiSystemRuntimeConfig Config,
    AiSystemRuntimeItemState[] Items);

internal sealed record AiCloudLocalStatus(
    DateTime? LastSyncUtc,
    int ItemCount,
    string LastError);

public static partial class AiCloudProfileService
{
    private const int SchemaVersion = 2;
    private const string RootFolderName = "Spankyho Optimizer";
    private const string AiFolderName = "AI";
    private const string FileName = "ai-maintenance-profile.json";
    private static readonly HttpClient Http = new();
    private static readonly SemaphoreSlim SyncGate = new(1, 1);
    private sealed record PendingCloudUpload(
        AiSystemRuntimeConfig Config, AiSystemRuntimeItemState[] Items, long AuthEpoch);
    private static readonly LatestSnapshotBackgroundQueue<PendingCloudUpload> BackgroundUploads =
        new(async pending =>
        {
            await SyncCoreAsync(pending.Config, pending.Items, CancellationToken.None, pending.AuthEpoch)
                .ConfigureAwait(false);
        });
    private static string _lastSnapshotFingerprint = string.Empty;
    private static string _lastCredentialFingerprint = string.Empty;
    private static DateTime _lastSuccessfulUploadUtc = DateTime.MinValue;
    private static readonly TimeSpan UploadDedupWindow = TimeSpan.FromMinutes(3);
    private static readonly string StateDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "SpankyhoOptimizer");
    private static readonly string StatusPath = Path.Combine(StateDir, "ai-cloud-status.json");
    private static readonly object StatusGate = new();
    private static AiCloudLocalStatus? CachedLocalStatus;
    private static DateTime CachedLocalStatusWriteUtc = DateTime.MinValue;

    public static AiCloudProfileStatus ReadStatus() =>
        ReadStatus(GoogleDriveOAuthService.ReadStatus());

    // The Runtime page already has a Google auth snapshot. Reuse the exact
    // same result for the cloud badge, avoiding a second token/cache read and
    // preventing two different login states from appearing in one render.
    public static AiCloudProfileStatus ReadStatus(GoogleDriveAuthStatus auth)
    {
        ArgumentNullException.ThrowIfNull(auth);
        AiCloudLocalStatus local = ReadLocalStatus();
        return new(
            auth.SignedIn,
            "Google Drive",
            auth.SignedIn ? "Google Drive / Spankyho Optimizer / AI" : "Nepřihlášeno",
            local.LastSyncUtc,
            local.ItemCount,
            string.IsNullOrWhiteSpace(auth.LastError) ? local.LastError : auth.LastError);
    }

    public static Task<bool> SyncNowAsync(
        AiSystemRuntimeConfig config,
        IEnumerable<AiSystemRuntimeItemState> items,
        CancellationToken token = default) =>
        Task.FromResult(false);

    private static async Task<bool> SyncCoreAsync(
        AiSystemRuntimeConfig config,
        IEnumerable<AiSystemRuntimeItemState> items,
        CancellationToken token,
        long authEpoch)
    {
        if (!config.CloudSyncEnabled ||
            !IsCloudAuthEpochCurrent(authEpoch, GoogleDriveOAuthService.ReadSessionEpoch()))
            return false;
        string? accessToken = await GoogleDriveOAuthService.GetAccessTokenAsync(token).ConfigureAwait(false);
        if (!IsCloudAuthEpochCurrent(authEpoch, GoogleDriveOAuthService.ReadSessionEpoch()))
            return false;
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            WriteLocalStatus(null, 0, "Google účet není přihlášený.");
            return false;
        }
        AiSystemRuntimeConfig cloudConfig = AiCloudProfilePolicy.SanitizeConfig(config);
        AiSystemRuntimeItemState[] rows = AiCloudProfilePolicy.SanitizeItems(items);
        var envelope = new AiCloudProfileEnvelope(
            SchemaVersion,
            DateTime.UtcNow,
            cloudConfig,
            rows);
        string json = JsonSerializer.Serialize(envelope);
        // The SHA-256 input stays byte-identical to the old UTF-8 JSON,
        // without allocating a second UTF-16 JSON string and re-encoding it.
        string fingerprint = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(
                JsonSerializer.SerializeToUtf8Bytes(new { config = cloudConfig, rows })));

        string credentialFingerprint = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(accessToken)));

        await SyncGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!IsCloudAuthEpochCurrent(authEpoch, GoogleDriveOAuthService.ReadSessionEpoch()))
                return false;
            if (CanReuseRecentUpload(_lastSnapshotFingerprint, fingerprint,
                    _lastCredentialFingerprint, credentialFingerprint, _lastSuccessfulUploadUtc, DateTime.UtcNow))
                return true;
            string? fileId = await FindFileIdAsync(accessToken, token).ConfigureAwait(false);
            if (!IsCloudAuthEpochCurrent(authEpoch, GoogleDriveOAuthService.ReadSessionEpoch()))
                return false;
            if (string.IsNullOrWhiteSpace(fileId))
                fileId = await CreateFileAsync(accessToken, token).ConfigureAwait(false);
            if (!IsCloudAuthEpochCurrent(authEpoch, GoogleDriveOAuthService.ReadSessionEpoch()))
                return false;

            if (string.IsNullOrWhiteSpace(fileId))
            {
                WriteLocalStatus(null, rows.Length, "Google Drive nevytvořil cloud profil.");
                return false;
            }

            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var request = new HttpRequestMessage(
                HttpMethod.Patch,
                $"https://www.googleapis.com/upload/drive/v3/files/{Uri.EscapeDataString(fileId)}?uploadType=media");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Content = content;
            if (!IsCloudAuthEpochCurrent(authEpoch, GoogleDriveOAuthService.ReadSessionEpoch()))
                return false;
            using HttpResponseMessage response = await Http.SendAsync(request, token).ConfigureAwait(false);
            if (!IsCloudAuthEpochCurrent(authEpoch, GoogleDriveOAuthService.ReadSessionEpoch()))
                return false;
            if (!response.IsSuccessStatusCode)
            {
                WriteLocalStatus(null, rows.Length, "Google Drive sync: " + response.StatusCode);
                return false;
            }

            _lastSnapshotFingerprint = fingerprint;
            _lastCredentialFingerprint = credentialFingerprint;
            _lastSuccessfulUploadUtc = DateTime.UtcNow;
            WriteLocalStatus(_lastSuccessfulUploadUtc, rows.Length, string.Empty);
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            WriteLocalStatus(null, rows.Length, ex.GetBaseException().Message);
            return false;
        }
        finally
        {
            SyncGate.Release();
        }
    }
    // Fingerprints represent SHA-256 digests; actual credentials are never persisted in this cache.
    internal static bool CanReuseRecentUpload(
        string lastPayload, string payload, string lastCredential, string credential,
        DateTime lastUploadUtc, DateTime nowUtc)
    {
        TimeSpan age = nowUtc - lastUploadUtc;
        return age >= TimeSpan.Zero && age < UploadDedupWindow &&
               string.Equals(lastPayload, payload, StringComparison.Ordinal) &&
               string.Equals(lastCredential, credential, StringComparison.Ordinal);
    }
    public static void SyncBestEffort(
        AiSystemRuntimeConfig config,
        IEnumerable<AiSystemRuntimeItemState> items)
    {
        // Cloud backup is disabled; never upload local AI state.
    }

    // A cloud request can outlive the Google account it was authorized for.
    // Every async boundary before local restore or remote upload must verify
    // that logout did not invalidate the original authorization generation.
    private static bool IsCloudAuthEpochCurrent(long captured, long current) =>
        captured == current;


}
