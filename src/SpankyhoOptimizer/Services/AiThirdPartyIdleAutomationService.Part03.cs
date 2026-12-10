using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiThirdPartyIdleAutomationService
{
    private async Task TickCoreAsync(
        AiSystemRuntimeConfig config, bool canOptimizeNow,
        bool gameActive, CancellationToken token,
        AiSystemSmoothnessHealth? telemetry, bool allowInactiveAppStartup,
        bool allowInactiveAppObservation)
    {
        var (handledPrep, now, enabled) = PrepareThirdPartyTickCore(config, canOptimizeNow, gameActive, allowInactiveAppObservation);
        if (handledPrep) return;

        // Never grant scan-cooldown credit before acquiring the lease:
        // another RuntimeHost may hold it, and our next 5s tick must retry.
        // Two RuntimeHosts may be alive simultaneously. A disk-based lease
        // serializes load, decision, write-ahead journal and restore. Re-read
        // the journal under that lease: another host might have acted first.
        FileStream? lease = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(JournalPath)!);
            lease = new FileStream(JournalPath + ".lease", FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException) { return; }
        catch (UnauthorizedAccessException) { return; }
        using (lease)
        try
        {
            if (await ThirdPartyJournalPhaseAsync(now, enabled, config)) return;
            var (handledGates, ownedPresence, mayObserveAny, profile, trustedPreferences) =
                ThirdPartyGatesPhase(now, enabled, config, canOptimizeNow, gameActive, allowInactiveAppObservation);
            if (handledGates) return;
            var (observed, startup, activity) = await ThirdPartyScansPhaseAsync(
                now, enabled, config, canOptimizeNow, gameActive, token, telemetry,
                ownedPresence, mayObserveAny, profile, trustedPreferences);
            if (await ThirdPartyRecoveryPhaseAsync(
                now, enabled, config, canOptimizeNow, gameActive, token, telemetry,
                trustedPreferences, profile, activity)) return;
            await ThirdPartyApplyPhaseAsync(
                now, enabled, canOptimizeNow, gameActive, token, allowInactiveAppStartup,
                ownedPresence, mayObserveAny, trustedPreferences, startup, observed);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            LogService.Error("ai-system", "AI third-party idle cycle failed", ex);
        }
    }
}
