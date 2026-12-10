using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> RunPowerPlanGuardSmokeAsyncPhase(string[] cli)
    {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30));
                var snapshot = await PowerPlanStateService.ReadAsync(cts.Token, forceRefresh: true);
                if (string.IsNullOrWhiteSpace(snapshot.ActiveGuid) ||
                    !snapshot.ActivePlan.Contains("Spankyho Performance", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Power Plan guard smoke vyžaduje aktivní Spankyho Performance profil.");
                await PowerPlanGuardService.EnsureAsync(snapshot.ActiveGuid, cts.Token);
                string? guarded = await PowerPlanGuardService.TryGetConfiguredGuidAsync(cts.Token);
                if (!string.Equals(snapshot.ActiveGuid, guarded, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Power Plan guard GUID mismatch active={snapshot.ActiveGuid} guard={guarded ?? "none"}");
                var guardStatus = await PowerPlanGuardService.ReadStatusAsync(snapshot.ActiveGuid, cts.Token);
                if (!guardStatus.LogonConfigured || !guardStatus.BootConfigured)
                    throw new InvalidOperationException($"Power Plan Boot/Logon guard mismatch boot={guardStatus.BootConfigured} logon={guardStatus.LogonConfigured}");

                await PowerPlanGuardService.DisableAsync(cts.Token);
                if (await PowerPlanGuardService.TryGetConfiguredGuidAsync(cts.Token) != null)
                    throw new InvalidOperationException("Power Plan guard delete smoke failed.");

                await PowerPlanGuardService.EnsureAsync(snapshot.ActiveGuid, cts.Token);
                guarded = await PowerPlanGuardService.TryGetConfiguredGuidAsync(cts.Token);
                if (!string.Equals(snapshot.ActiveGuid, guarded, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Power Plan guard recreate smoke failed.");
                // Every reason is reported, not just the first: a null path means
                // no installed host to trust, and a stale version means the task
                // would launch a binary that cannot run the guard mode. The version
                // text comes from the same reader the gate uses, never a second one.
                string? verifiedHost = PowerPlanGuardService.GuardHostPath();
                bool hostPresent = verifiedHost is not null && File.Exists(verifiedHost);
                string hostVersionText = string.Empty;
                bool hostCurrent = hostPresent
                    && PowerPlanGuardService.IsGuardHostVersionCurrent(verifiedHost!, out hostVersionText);
                if (!hostPresent || !hostCurrent)
                    throw new InvalidOperationException(
                        $"Power Plan guard host po recreate není ověřen path={verifiedHost ?? "<none>"} version={hostVersionText}.");

                long guardRunCursor = await PowerPlanGuardService.RunNowAsync(
                    snapshot.ActiveGuid, cts.Token);
                await Task.Delay(1200, cts.Token);
                var afterRun = await PowerPlanStateService.ReadAsync(cts.Token, forceRefresh: true);
                if (!string.Equals(afterRun.ActiveGuid, snapshot.ActiveGuid, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Power Plan guard run změnil/neudržel aktivní GUID. expected={snapshot.ActiveGuid} actual={afterRun.ActiveGuid ?? "none"}");
                foreach (string id in new[] { "disk", "display", "sleep", "hibernate" })
                {
                    var setting = afterRun.Settings.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                    if (setting?.IsApplied != true)
                        throw new InvalidOperationException($"Power Plan guard critical read-back selhal: {id}={setting?.CurrentText ?? "missing"}");
                }

                guardStatus = await PowerPlanGuardService.ReadStatusAsync(
                    snapshot.ActiveGuid, cts.Token,
                    minimumStatusRecordOffset: guardRunCursor);
                if (!guardStatus.LogonConfigured || !guardStatus.BootConfigured || !guardStatus.LastRunOk)
                    throw new InvalidOperationException($"Power Plan guard final status selhal boot={guardStatus.BootConfigured} logon={guardStatus.LogonConfigured} last={guardStatus.LastResult}");

                LogService.Info($"POWER_PLAN_GUARD_SMOKE_OK guid={guarded} boot=ok logon=ok deleteRecreate=ok runNow=ok activeReadback=ok criticalNever=4");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("POWER_PLAN_GUARD_SMOKE_FAIL", ex); Environment.Exit(56); }
            return true;
    }
}

