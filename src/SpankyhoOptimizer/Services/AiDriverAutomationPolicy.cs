using System;
using System.ServiceProcess;

namespace SpankyhoOptimizer.Services;

public static class AiDriverAutomationPolicy
{
    public static readonly TimeSpan MinimumObservation = TimeSpan.FromMinutes(30);
    // No indefinitely disabled demand-start driver after an AI experiment.
    public static readonly TimeSpan MaximumDisableHold = TimeSpan.FromHours(24);

    public static bool ShouldRelease(AiSystemRuntimeItemState state, DateTime nowUtc)
    {
        if (RustNativeCore.TryAiDriverShouldRelease(
                state.Managed, state.Sleeping, state.OriginalServiceStart == 3,
                string.Equals(state.Kind, "driver", StringComparison.OrdinalIgnoreCase),
                state.LastChangedUtc, nowUtc, out bool release))
            return release;
        return ManagedShouldRelease(state, nowUtc);
    }

    public static bool IsEligibleStartType(int start)
    {
        if (RustNativeCore.TryAiDriverEligibleStart(start, out bool eligible))
            return eligible;
        return ManagedIsEligibleStartType(start);
    }

    // A filesystem filter Type=2 is not a safe demand-start kernel
    // peripheral experiment. Both discovery and final mutation agree.
    internal static bool IsEligibleDriverType(int serviceType)
    {
        if (RustNativeCore.TryAiDriverEligibleType(serviceType, out bool eligible))
            return eligible;
        return ManagedIsEligibleDriverType(serviceType);
    }

    internal static readonly TimeSpan MaximumObservationGap = TimeSpan.FromMinutes(10);

    // Do not credit stale observations across agent restarts, machine sleep,
    // missed scan cycles or backwards system-clock corrections.
    internal static DateTime ObservationStart(
        DateTime? firstUtc, DateTime? lastUtc, DateTime nowUtc)
    {
        if (RustNativeCore.TryAiDriverObservationStart(firstUtc, lastUtc, nowUtc, out DateTime start))
            return start;
        return ManagedObservationStart(firstUtc, lastUtc, nowUtc);
    }

    internal static string? LiveDriverBlockReason(
        bool discovered, ServiceControllerStatus liveStatus)
    {
        if (RustNativeCore.TryAiDriverLiveBlockCode(discovered, (int)liveStatus, out int code))
        {
            return code switch
            {
                0 => null,
                1 => "driver not found in live SCM inventory",
                2 => $"driver SCM state is {liveStatus}; not inactive",
                _ => ManagedLiveDriverBlockReason(discovered, liveStatus)
            };
        }
        return ManagedLiveDriverBlockReason(discovered, liveStatus);
    }

    // Independent readback at the final write boundary: do not trust a
    // previously sampled optional-device registry state as write permission.
    internal static string? MutationBlockReason(
        bool installed, bool windowsOwned, int serviceType,
        int currentStart, bool attachedDevice, bool freshQuietEvidence)
    {
        if (RustNativeCore.TryAiDriverMutationBlockCode(
                installed, windowsOwned, serviceType, currentStart,
                attachedDevice, freshQuietEvidence, out int code))
        {
            return code switch
            {
                0 => null,
                1 => "driver disappeared before mutation",
                2 => "driver ownership changed before mutation",
                3 => "only optional kernel drivers are eligible",
                4 => "driver start mode changed or is not demand-start",
                5 => "device attached before driver mutation",
                6 => "fresh quiet CPU/RAM/disk evidence unavailable",
                _ => ManagedMutationBlockReason(
                    installed, windowsOwned, serviceType, currentStart,
                    attachedDevice, freshQuietEvidence)
            };
        }
        return ManagedMutationBlockReason(
            installed, windowsOwned, serviceType, currentStart,
            attachedDevice, freshQuietEvidence);
    }

    // A detected device is grounds for prompt recovery, never permission to
    // invent an unknown original driver start setting from a corrupt journal.
    public static bool CanRestoreAttachedDevice(
        AiSystemRuntimeItemState state, int currentStart, bool attached)
    {
        if (RustNativeCore.TryAiDriverCanRestoreAttached(
                state.Managed, state.Sleeping, state.OriginalServiceStart == 3,
                string.Equals(state.Kind, "driver", StringComparison.OrdinalIgnoreCase),
                currentStart, attached, out bool restore))
            return restore;
        return ManagedCanRestoreAttachedDevice(state, currentStart, attached);
    }

    public static TimeSpan RequiredObservation(int configuredSeconds)
    {
        if (RustNativeCore.TryAiDriverRequiredObservation(configuredSeconds, out TimeSpan required))
            return required;
        return ManagedRequiredObservation(configuredSeconds);
    }

    public static string IneligibleReason(int start)
    {
        if (RustNativeCore.TryAiDriverIneligibleReasonCode(start, out int code))
        {
            return code switch
            {
                1 => "boot-start driver: automatic disable forbidden",
                2 => "system-start driver: automatic disable forbidden",
                3 => "auto-start driver: automatic disable forbidden",
                4 => "driver already disabled",
                5 => "unsupported driver start type",
                _ => ManagedIneligibleReason(start)
            };
        }
        return ManagedIneligibleReason(start);
    }

    private static bool ManagedShouldRelease(AiSystemRuntimeItemState state, DateTime nowUtc) =>
        state.Managed && state.Sleeping &&
        state.OriginalServiceStart == 3 &&
        string.Equals(state.Kind, "driver", StringComparison.OrdinalIgnoreCase) &&
        (state.LastChangedUtc is not DateTime changed || changed > nowUtc ||
         nowUtc - changed >= MaximumDisableHold);

    private static bool ManagedIsEligibleStartType(int start) => start == 3;

    private static bool ManagedIsEligibleDriverType(int serviceType) => serviceType == 1;

    private static DateTime ManagedObservationStart(
        DateTime? firstUtc, DateTime? lastUtc, DateTime nowUtc) =>
        nowUtc.Kind != DateTimeKind.Utc ||
        firstUtc is not DateTime first || first.Kind != DateTimeKind.Utc ||
        lastUtc is not DateTime last || last.Kind != DateTimeKind.Utc ||
        first > last || last > nowUtc ||
        nowUtc - last > MaximumObservationGap
            ? nowUtc : first;

    private static string? ManagedLiveDriverBlockReason(
        bool discovered, ServiceControllerStatus liveStatus) =>
        !discovered ? "driver not found in live SCM inventory" :
        liveStatus == ServiceControllerStatus.Stopped ? null :
        $"driver SCM state is {liveStatus}; not inactive";

    private static string? ManagedMutationBlockReason(
        bool installed, bool windowsOwned, int serviceType,
        int currentStart, bool attachedDevice, bool freshQuietEvidence)
    {
        if (!installed) return "driver disappeared before mutation";
        if (!windowsOwned) return "driver ownership changed before mutation";
        if (!ManagedIsEligibleDriverType(serviceType))
            return "only optional kernel drivers are eligible";
        if (currentStart != 3) return "driver start mode changed or is not demand-start";
        if (attachedDevice) return "device attached before driver mutation";
        if (!freshQuietEvidence) return "fresh quiet CPU/RAM/disk evidence unavailable";
        return null;
    }

    private static bool ManagedCanRestoreAttachedDevice(
        AiSystemRuntimeItemState state, int currentStart, bool attached) =>
        attached && currentStart == 4 && state.Managed && state.Sleeping &&
        state.OriginalServiceStart == 3 &&
        string.Equals(state.Kind, "driver", StringComparison.OrdinalIgnoreCase);

    private static TimeSpan ManagedRequiredObservation(int configuredSeconds)
    {
        TimeSpan configured = TimeSpan.FromSeconds(Math.Clamp(configuredSeconds, 0, 3600));
        return configured > MinimumObservation ? configured : MinimumObservation;
    }

    private static string ManagedIneligibleReason(int start) => start switch
    {
        0 => "boot-start driver: automatic disable forbidden",
        1 => "system-start driver: automatic disable forbidden",
        2 => "auto-start driver: automatic disable forbidden",
        4 => "driver already disabled",
        _ => "unsupported driver start type"
    };
}
