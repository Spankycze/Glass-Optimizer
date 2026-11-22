using System;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Measured benefit does not justify indefinitely stopping Windows services.
/// Verified A/B/A changes are periodically relinquished so Windows can use
/// the service and AI can observe a fresh baseline before reconsidering it.
/// </summary>
internal static class AiVerifiedServiceHoldPolicy
{
    internal static readonly TimeSpan MaximumHold = TimeSpan.FromHours(6);

    internal static bool ShouldRelease(AiSystemRuntimeItemState state, DateTime nowUtc) =>
        RustNativeCore.MaintenanceHoldRelease(1, state, nowUtc) == 2;

    internal static bool ServiceStartModeStillOwned(int? originalStart, int liveStart) =>
        RustNativeCore.MaintenanceServiceWakeup(0, originalStart, liveStart) == 1;

    internal static string WakeupDecision(int? originalStart, int liveStart) =>
        RustNativeCore.MaintenanceServiceWakeup(1, originalStart, liveStart) switch
        {
            0 => "external",
            1 => "restore-owned",
            2 => "already-restored",
            _ => throw new InvalidOperationException("NativeCore service ownership unavailable.")
        };

    internal static bool RequiresRestoreStartWrite(int? originalStart, int liveStart) =>
        RustNativeCore.MaintenanceServiceWakeup(2, originalStart, liveStart) == 1;

    internal static string RunFunctionalSmoke()
    {
        DateTime now = new(2026, 10, 13, 12, 0, 0, DateTimeKind.Utc);
        var state = new AiSystemRuntimeItemState(
            "service", "Fixture", true, true, string.Empty, null, null,
            2, null, true, 0, "verified",
            LastChangedUtc: now.AddHours(-5),
            PerformanceVerified: true);
        if (ShouldRelease(state, now) ||
            !ShouldRelease(state with { LastChangedUtc = now.AddHours(-6) }, now) ||
            !ShouldRelease(state with { LastChangedUtc = null }, now) ||
            !ShouldRelease(state with { LastChangedUtc = now.AddMinutes(1) }, now) ||
            ShouldRelease(state with { Kind = "task", LastChangedUtc = null }, now) ||
            ShouldRelease(state with { Managed = false, LastChangedUtc = null }, now) ||
            ShouldRelease(state with { PerformanceVerified = false,
                LastChangedUtc = null }, now) ||
            !ServiceStartModeStillOwned(2, 3) ||
            !ServiceStartModeStillOwned(3, 3) ||
            ServiceStartModeStillOwned(2, 4) ||
            ServiceStartModeStillOwned(null, 3))
            throw new InvalidOperationException(
                "AI verified-service hold expiration or external start-mode guard regressed.");

        return "AI_SERVICE_VERIFIED_HOLD_SMOKE_OK cap6h=true " +
            "unknownLegacyAgeRestores=true manualStartOverridePreserved=true writes=0";
    }
}