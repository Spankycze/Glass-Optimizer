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

    private static async Task<bool> SyncCoreAsyncPhase(CancellationToken token, long authEpoch, string? accessToken, AiSystemRuntimeItemState[] rows, string json, string fingerprint, string credentialFingerprint)
    {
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
}
