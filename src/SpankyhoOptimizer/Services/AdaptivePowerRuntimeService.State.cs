using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AdaptivePowerRuntimeService
{
    internal static bool CanReuseEppStatusRead(bool readKnown, bool mutationAttempted,
        string? statusGuid, string? preflightGuid) =>
        RustNativeCore.PowerStatusReuse(readKnown, mutationAttempted, statusGuid, preflightGuid);

    // Same native preflight/plan/mutation safety contract applies to Boost.
    // The value MUST be read again after any attempted power change.
    internal static bool CanReuseBoostStatusRead(bool readKnown, bool mutationAttempted,
        string? statusGuid, string? preflightGuid) =>
        CanReuseEppStatusRead(readKnown, mutationAttempted, statusGuid, preflightGuid);

    internal static string RunEppStatusReadPolicySmoke()
    {
        const string plan = "a1b2-c3d4";
        if (!CanReuseEppStatusRead(true, false, plan, plan.ToUpperInvariant()) ||
            CanReuseEppStatusRead(false, false, plan, plan) ||
            CanReuseEppStatusRead(true, true, plan, plan) ||
            CanReuseEppStatusRead(true, false, plan, "other-plan") ||
            CanReuseEppStatusRead(true, false, "", plan) ||
            CanReuseEppStatusRead(true, false, plan, null))
            throw new InvalidOperationException("EPP status read-after-mutation/plan switch safety regression.");
        return "ADAPTIVE_EPP_STATUS_REUSE_SMOKE_OK unchangedPlanReuse=true " +
            "failedWriteForcesRefresh=true planChangeForcesRefresh=true unknownForcesRefresh=true";
    }

    public static bool IsStatusFresh(
        AdaptivePowerRuntimeStatus? status,
        DateTime nowUtc,
        TimeSpan? maximumAge = null) =>
        RustNativeCore.PowerStatusFresh(status, nowUtc, maximumAge);

    public static AdaptivePowerRuntimeStatus? ReadStatus()
    {
        try
        {
            string path = AdaptivePowerRuntimePathPolicy.ResolveLoadPath();
            return StatusReadCache.Read(path);
        }
        catch
        {
            return null;
        }
    }

    // The foreground app needs immediate mode/game/EPP transitions, not a
    // new atomic JSON file every time the busiest process name fluctuates.
    internal static bool ShouldWriteAdaptiveStatus(AdaptivePowerStatusKey? previousCriticalKey,
        AdaptivePowerStatusKey nextCriticalKey, DateTime lastWriteUtc, DateTime nowUtc) =>
        RustNativeCore.PowerStatusWriteDue(previousCriticalKey != nextCriticalKey, lastWriteUtc, nowUtc);

    internal static string RunAdaptiveStatusHotpathSmoke()
    {
        return RunAdaptiveStatusHotpathSmokePhase();
    }

    // Read-only baseline comparison on the same machine: old duplicate
    // scheme/config metadata reads vs one snapshot shared within one tick.
    internal static string RunAdaptiveSharedTickSmoke()
    {
        return RunAdaptiveSharedTickSmokePhase();
    }

    // A/B of the exact read-only Windows registry operation eliminated from
    // the normal AI EPP tick. Power mutation still performs its own verified
    // re-read under AiPowerGate, and disabled AI never touches live settings.
    internal static string RunEppSameTickReuseSmoke()
    {
        if (!TryGetActiveSpankyScheme(out string? guid) || string.IsNullOrWhiteSpace(guid))
            return "ADAPTIVE_EPP_REGISTRY_REUSE_SMOKE_OK skipped=no-active-spanky-plan";

        const int cycles = 256;
        bool readable = TryReadAcSetting(guid, EppSetting, out _);
        long startBytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < cycles; i++)
        {
            _ = TryReadAcSetting(guid, EppSetting, out _);
            _ = TryReadAcSetting(guid, EppSetting, out _);
        }
        double repeatedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long repeatedBytes = GC.GetAllocatedBytesForCurrentThread() - startBytes;

        startBytes = GC.GetAllocatedBytesForCurrentThread();
        start = Stopwatch.GetTimestamp();
        for (int i = 0; i < cycles; i++)
        {
            bool known = TryReadAcSetting(guid, EppSetting, out int first);
            // Identical native snapshot is reused by the mode-selection
            // preflight; fresh read-back is still required before writes.
            int reused = first;
            _ = known && reused >= 0;
        }
        double reusedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long reusedBytes = GC.GetAllocatedBytesForCurrentThread() - startBytes;
        return $"ADAPTIVE_EPP_REGISTRY_REUSE_SMOKE_OK cycles={cycles} " +
            $"previousReads={cycles * 2} reusedReads={cycles} " +
            $"readable={readable} beforeMs={repeatedMs:F3} afterMs={reusedMs:F3} " +
            $"beforeAllocatedB={repeatedBytes} afterAllocatedB={reusedBytes} " +
            "mutations=0";
    }


    // Cíle náběhové rampy pro jeden zátěžový režim. Čistá funkce základního
    // profilu a režimu, bez přístupu k systému – proto ji lze porovnat se stejnou
    // funkcí na straně rustového hostitele (adaptive_power::profile::ramp_targets).
    internal readonly record struct AdaptiveRampTargets(int IncThreshold, int PerfCheckMs, int DecTime, int CoreMin);


    // Základ profilu zjišťuje hardware (přítomnost baterie, identifikace CPU).
    // Rust hostitel ho načítá jednou při startu, proto je cached i zde – a
    // hlavně: cíle rampy i self-heal musí vycházet ze stejného snapshotu, jinak
    // by dvě cesty léčily různé hodnoty a vzájemně si odporovaly.
    private static readonly Lazy<PerformanceProfilesService.AdaptivePowerProfile> AdaptiveProfileSnapshot =
        new(PerformanceProfilesService.GetAdaptivePowerProfile,
            LazyThreadSafetyMode.ExecutionAndPublication);


}
