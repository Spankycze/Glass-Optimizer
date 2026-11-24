using System;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Independent decisions for the Optimizer's OWN scheduled maintenance and
/// optional cloud uploads. Nothing here creates workload modes, changes
/// adapters/DNS/MTU/TCP/RSS/interrupt moderation or limits browser traffic.
/// </summary>
internal static class AiAutomaticWorkloadSafetyPolicy
{
    private const int SmoothStateAbsent = -1;
    private const int SmoothStateOther = 0;
    private const int SmoothStateNormal = 1;
    private const int SmoothStatePressure = 2;
    private const int SmoothStateGaming = 3;
    private const int SmoothStateUnknown = 4;

    internal static int MaintenanceIntervalSeconds(
        int currentSeconds, AiWorkloadClass workload,
        AiSystemSmoothnessHealth? smooth, DateTime nowUtc)
    {
        int workloadSeconds = AiSelfOptimizationPolicy.ApplyWorkloadFloor(
            Math.Clamp(currentSeconds, 45, 240), workload);
        bool present = smooth is not null;
        bool fresh = present && AiSystemSmoothnessGuardService.IsFresh(
            smooth!.UpdatedUtc, nowUtc, TimeSpan.FromSeconds(90));
        int state = present ? SmoothStateCode(smooth!.State) : SmoothStateAbsent;
        if (RustNativeCore.TryAiAutomaticMaintenanceIntervalSeconds(
                workloadSeconds, present, fresh, state, out int seconds))
            return seconds;

        if (!fresh)
            return Math.Max(workloadSeconds, 180);
        return state switch
        {
            SmoothStatePressure => Math.Max(workloadSeconds, 240),
            SmoothStateGaming or SmoothStateUnknown => Math.Max(workloadSeconds, 180),
            _ => workloadSeconds
        };
    }

    internal static bool CanUploadOwnCloudProfile(
        AiWorkloadClass workload, AiSystemSmoothnessHealth? smooth, DateTime nowUtc)
    {
        if (!AiCloudProfilePolicy.ShouldBackgroundSync(workload))
            return false;
        bool present = smooth is not null;
        bool fresh = present && AiSystemSmoothnessGuardService.IsFresh(
            smooth!.UpdatedUtc, nowUtc, TimeSpan.FromSeconds(90));
        int state = present ? SmoothStateCode(smooth!.State) : SmoothStateAbsent;
        bool gameActive = smooth?.GameActive ?? false;
        if (RustNativeCore.TryAiAutomaticCanUploadOwnCloudProfile(
                true, present, fresh, state, gameActive, out bool allowed))
            return allowed;
        return present && fresh && state == SmoothStateNormal && !gameActive;
    }

    private static int SmoothStateCode(string state) => state switch
    {
        "Normal" => SmoothStateNormal,
        "CPU pressure" or "Single-core pressure" or "Memory pressure" or
            "Disk pressure" or "Disk latency" => SmoothStatePressure,
        "Gaming" => SmoothStateGaming,
        "Unknown" => SmoothStateUnknown,
        _ => SmoothStateOther
    };

    internal static string RunFunctionalSmoke()
    {
        DateTime now = new(2026, 10, 13, 12, 0, 0, DateTimeKind.Utc);
        var smooth = new AiSystemSmoothnessHealth(
            now.AddSeconds(-15), 8, 40, 12, "Normal", "", false);
        if (MaintenanceIntervalSeconds(60, AiWorkloadClass.Background, smooth, now) != 60 ||
            MaintenanceIntervalSeconds(60, AiWorkloadClass.Interactive, smooth, now) != 120 ||
            MaintenanceIntervalSeconds(60, AiWorkloadClass.Game, smooth, now) != 180 ||
            MaintenanceIntervalSeconds(60, AiWorkloadClass.Background,
                smooth with { State = "Disk latency" }, now) != 240 ||
            MaintenanceIntervalSeconds(60, AiWorkloadClass.Background,
                smooth with { State = "Memory pressure" }, now) != 240 ||
            MaintenanceIntervalSeconds(60, AiWorkloadClass.Background, null, now) != 180 ||
            MaintenanceIntervalSeconds(60, AiWorkloadClass.Background,
                smooth with { UpdatedUtc = now.AddMinutes(-3) }, now) != 180 ||
            !CanUploadOwnCloudProfile(AiWorkloadClass.Background, smooth, now) ||
            CanUploadOwnCloudProfile(AiWorkloadClass.Game, smooth, now) ||
            CanUploadOwnCloudProfile(AiWorkloadClass.Interactive, smooth, now) ||
            CanUploadOwnCloudProfile(AiWorkloadClass.Background,
                smooth with { State = "Disk pressure" }, now) ||
            CanUploadOwnCloudProfile(AiWorkloadClass.Background,
                smooth with { UpdatedUtc = now.AddMinutes(-3) }, now))
            throw new InvalidOperationException(
                "AI automatic workload control allowed intrusive background maintenance.");
        return "AI_AUTOMATIC_WORKLOAD_SMOKE_OK profiles=false " +
               "diskCpuRamPressureDefersOwnWork=true ownCloudTransferOnlyWhenQuiet=true " +
               "networkSettingsUntouched=true writes=0";
    }
}
