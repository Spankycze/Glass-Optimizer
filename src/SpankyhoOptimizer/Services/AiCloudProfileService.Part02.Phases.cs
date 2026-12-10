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

    private static async Task<int> RestoreDisabledCoreAsyncPhase(CancellationToken token, long authEpoch, System.Net.Http.HttpRequestMessage request)
    {
        if (!IsCloudAuthEpochCurrent(authEpoch, GoogleDriveOAuthService.ReadSessionEpoch()))
            return 0;
        using HttpResponseMessage response = await Http.SendAsync(request, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode ||
            !IsCloudAuthEpochCurrent(authEpoch, GoogleDriveOAuthService.ReadSessionEpoch()))
            return 0;

        string json = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        AiCloudProfileEnvelope? profile = JsonSerializer.Deserialize<AiCloudProfileEnvelope>(json);
        if (profile == null || profile.SchemaVersion > SchemaVersion)
            return 0;
        AiSystemRuntimeConfig safeConfig = AiCloudProfilePolicy.SanitizeConfig(profile.Config);
        AiSystemRuntimeItemState[] safeItems = AiCloudProfilePolicy.SanitizeItems(profile.Items);
        // Never import cloud preferences after a completed Google sign-out.
        if (!IsCloudAuthEpochCurrent(authEpoch, GoogleDriveOAuthService.ReadSessionEpoch()))
            return 0;
        AiSystemResourceManagerService.SaveConfig(safeConfig);
        int imported = AiSystemResourceManagerService.ImportCloudMemory(safeItems);
        WriteLocalStatus(DateTime.UtcNow, safeItems.Length, string.Empty);
        return imported;
    }
}
