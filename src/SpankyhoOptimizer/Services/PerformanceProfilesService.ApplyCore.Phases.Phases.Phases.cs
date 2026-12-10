using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class PerformanceProfilesService
{

    private static async Task<string> ApplyPerformanceVerifyPhaseAsyncPhase(ApplyCoreState state, CancellationToken ct, IReadOnlyDictionary<string, string> powerAliases, (string Subgroup, string Setting, int Expected)[] verifyItems)
    {
        var verifyPerf = System.Diagnostics.Stopwatch.StartNew();
        var readBackMismatches = await VerifyPowerValuesBatchAsync(state.NewGuid, verifyItems, ct);
        if (readBackMismatches.Count > 0)
        {
            LogService.Info("performance", $"POWER_READBACK_RETRY count={readBackMismatches.Count}");
            int retryNative = 0;
            foreach (var item in readBackMismatches)
            {
                // The first pass already writes natively, so the retry has no
                // reason to launch a process per setting when the core answers.
                if (TryWritePlanAcValueNative(
                        state.NewGuid, item.Subgroup, item.Setting, item.Expected, powerAliases))
                {
                    retryNative++;
                    continue;
                }
                await RequirePowerCfgAsync(
                    $"/setacvalueindex {state.NewGuid} {item.Subgroup} {item.Setting} {item.Expected}", ct);
            }
            LogService.Info("performance", $"POWER_READBACK_RETRY_NATIVE writes={retryNative} of={readBackMismatches.Count}");
            if (!RustNativeCore.TrySetActivePowerScheme(Guid.Parse(state.NewGuid)))
                await RequirePowerCfgAsync($"/setactive {state.NewGuid}", ct);
            var remainingMismatches = await VerifyPowerValuesBatchAsync(state.NewGuid, verifyItems, ct);
            if (remainingMismatches.Count > 0)
            {
                var item = remainingMismatches[0];
                throw new InvalidOperationException(
                    $"Read-back {item.Setting} nepotvrdil hodnotu {item.Expected} ani po opakování zápisu.");
            }
        }
        LogService.Info("performance", $"POWER_READBACK_BATCH count={verifyItems.Length} ms={verifyPerf.ElapsedMilliseconds}");
        state.ProgressStep = 44; ApplyCoreReport(state, "Ověření", "Read-back hlavních Adaptive CPU V3 hodnot je v pořádku.", 96);

        (state.GuardCommitted, var result) = await PersistPerformanceProfileAsync(state.Adaptive, ct, state.Vendor, state.Cpu, state.Mobile, state.Epp, state.NewGuid, state.CreatedNew, state.DuplicateGuids, state.Progress).ConfigureAwait(false);
        return result;
    }
}
