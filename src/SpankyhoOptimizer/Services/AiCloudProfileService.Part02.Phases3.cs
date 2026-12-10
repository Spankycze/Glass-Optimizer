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

    internal static async Task<string> RunCloudAuthEpochSmokeAsyncPhase()
    {
        if (!IsCloudAuthEpochCurrent(7, 7))
            throw new InvalidOperationException("Current Google session was rejected.");
        if (IsCloudAuthEpochCurrent(7, 8))
            throw new InvalidOperationException(
                "An in-flight cloud restore could import into local settings after Google sign-out.");
        if (IsCloudAuthEpochCurrent(8, 7))
            throw new InvalidOperationException(
                "An older cloud upload might be accepted by a different Google auth epoch.");

        // Drive returns only after the user has signed out. No Google account,
        // credential, local state file or HTTP connection is used by this test.
        var networkWait = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        int epoch = 7;
        int localCommits = 0;
        int cloudUploads = 0;
        async Task SimulatedRestore()
        {
            int captured = epoch;
            await networkWait.Task.ConfigureAwait(false);
            if (IsCloudAuthEpochCurrent(captured, epoch))
                Interlocked.Increment(ref localCommits);
        }
        Task staleRestore = SimulatedRestore();
        int pendingUploadEpoch = epoch;
        epoch = 8; // Synthetic logout, NOT GoogleDriveOAuthService.SignOut().
        networkWait.TrySetResult(true);
        await staleRestore.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        if (IsCloudAuthEpochCurrent(pendingUploadEpoch, epoch))
            Interlocked.Increment(ref cloudUploads);

        if (localCommits != 0 || cloudUploads != 0)
            throw new InvalidOperationException("Stale Google session committed restored or queued data.");
        return "AI_CLOUD_AUTH_EPOCH_SMOKE_OK sameSessionAllowed=true " +
               "staleRestoreRejected=true staleUploadRejected=true " +
               "asyncLogoutFence=true networkCalls=0 userFilesTouched=0";
    }
}

