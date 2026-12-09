using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryThirdPartyCpuIntervalUsage(
        double prevCpuSec,
        double currCpuSec,
        double wallSec,
        int logicalProcessors,
        out double deltaSec,
        out double allCoresPct)
    {
        deltaSec = double.NaN;
        allCoresPct = double.NaN;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_cpu_interval_usage(
                prevCpuSec, currCpuSec, wallSec, logicalProcessors,
                out double d, out double p);
            if (rc == 1)
            {
                deltaSec = d;
                allCoresPct = p;
                return true;
            }
            return rc == 0;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyIsUiFeedbackEligible(
        DateTime updatedUtc,
        DateTime nowUtc,
        bool isDeferredStartupVerdict,
        bool hasActiveStartupOwnerSameApp,
        out bool eligible)
    {
        eligible = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_is_ui_feedback_eligible(
                updatedUtc.Ticks,
                nowUtc.Ticks,
                (byte)(isDeferredStartupVerdict ? 1 : 0),
                (byte)(hasActiveStartupOwnerSameApp ? 1 : 0));
            if (rc is not (0 or 1))
                return false;
            eligible = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyShouldEmitPerfReport(
        DateTime reportAtUtc,
        DateTime nowUtc,
        out bool shouldEmit)
    {
        shouldEmit = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_should_emit_perf_report(
                reportAtUtc.Ticks, nowUtc.Ticks);
            if (rc is not (0 or 1))
                return false;
            shouldEmit = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyShouldResetIdleObservation(
        bool enabled,
        bool canOptimizeNow,
        bool allowInactiveAppObservation,
        bool gameActive,
        out bool shouldReset)
    {
        shouldReset = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_should_reset_idle_observation(
                (byte)(enabled ? 1 : 0),
                (byte)(canOptimizeNow ? 1 : 0),
                (byte)(allowInactiveAppObservation ? 1 : 0),
                (byte)(gameActive ? 1 : 0));
            if (rc is not (0 or 1))
                return false;
            shouldReset = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyIsWithinActiveScanCooldown(
        bool configurationChanged,
        bool journalHealthy,
        bool enabled,
        int ownedCount,
        DateTime lastScanUtc,
        DateTime nowUtc,
        out bool withinCooldown)
    {
        withinCooldown = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_is_within_active_scan_cooldown(
                (byte)(configurationChanged ? 1 : 0),
                (byte)(journalHealthy ? 1 : 0),
                (byte)(enabled ? 1 : 0),
                ownedCount,
                lastScanUtc.Ticks,
                nowUtc.Ticks);
            if (rc is not (0 or 1))
                return false;
            withinCooldown = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyShouldKeepOwnedEntry(
        bool withinHold,
        bool trustedPreferences,
        bool noGainRollback,
        bool ownerPending,
        bool appActive,
        bool userKeepsApp,
        bool externallyRestored,
        out bool shouldKeep)
    {
        shouldKeep = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_should_keep_owned_entry(
                (byte)(withinHold ? 1 : 0),
                (byte)(trustedPreferences ? 1 : 0),
                (byte)(noGainRollback ? 1 : 0),
                (byte)(ownerPending ? 1 : 0),
                (byte)(appActive ? 1 : 0),
                (byte)(userKeepsApp ? 1 : 0),
                (byte)(externallyRestored ? 1 : 0));
            if (rc is not (0 or 1))
                return false;
            shouldKeep = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyAllowPassiveReference(
        ThirdPartyPassiveReferenceNativeInput input,
        out bool allowed)
    {
        allowed = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_allow_passive_reference(ref input);
            if (rc is not (0 or 1))
                return false;
            allowed = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyClassifyRestoreReason(
        bool userKeepsApp,
        bool noGainRollback,
        bool appActive,
        bool externallyRestored,
        out string reason)
    {
        reason = "AI-off-or-hold-expired";
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_classify_restore_reason(
                (byte)(userKeepsApp ? 1 : 0),
                (byte)(noGainRollback ? 1 : 0),
                (byte)(appActive ? 1 : 0),
                (byte)(externallyRestored ? 1 : 0));
            switch (rc)
            {
                case 0: reason = "AI-off-or-hold-expired"; return true;
                case 1: reason = "user-keeps-app"; return true;
                case 2: reason = "no-measurable-resource-trend"; return true;
                case 3: reason = "app-in-use"; return true;
                case 4: reason = "external-native-override"; return true;
                default: return false;
            }
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
