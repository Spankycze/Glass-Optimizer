using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class FanProfileService
{

    public static async Task RunWatchdogAsyncPhase(CancellationToken token)
    {
        try
        {
            string currentVersion = typeof(FanProfileService).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
            // Invalid version metadata is not a trusted update signal.
            // The ordinary heartbeat fallback still protects fan liveness.
            bool versionTrusted = TryReadAgentVersion(AgentVersionPath,
                out string runningVersion);
            bool needsUpdate = versionTrusted &&
                FanAgentVersionPolicy.ShouldRequestUpdate(currentVersion, runningVersion);

            if (needsUpdate)
                EnsureAgentUpdated();
            else if (IsHeartbeatFresh(TimeSpan.FromSeconds(30)))
                return;

            LogService.Info("lianli", needsUpdate
                ? $"FAN_WATCHDOG update required old={runningVersion} new={currentVersion}"
                : "FAN_WATCHDOG stale heartbeat -> starting agent");
            StartAgentIfNeeded();
            await Task.Delay(1200, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            LogService.Error("lianli", "Fan watchdog failed", ex);
        }
    }
}
