using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const uint AiResourceTelemetryAbi = 0x000D8E00;
    private static int _aiResourceTelemetryAbi = -1;

    private static bool AiResourceTelemetryAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_aiResourceTelemetryAbi < 0)
                _aiResourceTelemetryAbi = Version >= AiResourceTelemetryAbi ? 1 : 0;
            return _aiResourceTelemetryAbi == 1;
        }
    }

    internal const int AiActionScopeSearch = 0;
    internal const int AiActionScopeServiceOptOut = 1;
    internal const int AiActionScopePnpDevice = 2;
    internal const int AiActionScopeMaintenanceTask = 3;
    internal const int AiActionScopeOptionalTask = 4;

    internal const int AiTickGateInventoryPressure = 1 << 0;
    internal const int AiTickGateAllowStorageGuardian = 1 << 1;
    internal const int AiTickGateMayObserveDormantApp = 1 << 2;
    internal const int AiTickGateAllowInactiveAppStartup = 1 << 3;
    internal const int AiTickGateCanOptimizeThirdPartyNow = 1 << 4;
    internal const int AiTickGateBlockedByForeignExperiment = 1 << 5;

    internal const int TelemetryBridgeGateStartVerifiedTask = 1 << 0;
    internal const int TelemetryBridgeGateQueryBeforeStart = 1 << 1;
    internal const int TelemetryBridgeGateReplaceVerifiedTask = 1 << 2;

    [StructLayout(LayoutKind.Sequential)]
    internal struct AiResourceTickGateNativeInput
    {
        public byte ConfigEnabled;
        public byte SelfOptimizationEnabled;
        public byte RecoverInterruptedTrials;
        public byte GameActive;
        public byte ExperimentActive;
        public byte ExperimentOwnedByMaintenance;
        public byte HasSmoothness;
        public byte SmoothnessIsNormal;
        public byte SmoothnessGameActive;
        public byte SmoothnessIsFresh90s;
        public byte ComparableQuietSample;
        public byte RealIdle;
        public byte MayStartOptionalWork;
        public byte Reserved0;
        public byte Reserved1;
        public byte Reserved2;
        public double LoadPercent;
        public double SmoothnessCpuLoadPercent;
        public double SmoothnessFreeRamGiB;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AiResourceHealthCountNativeInput
    {
        public int Managed;
        public int Sleeping;
        public int Blocked;
        public int ServiceManaged;
        public int TaskManaged;
        public int DriverManaged;
        public int OptionalTaskManagedCount;
        public byte SearchManaged;
        public byte BluetoothManaged;
        public byte LocationManaged;
        public byte UnusedPnpManaged;
        public byte SearchMaintenanceTaskManaged;
        public byte Reserved0;
        public byte Reserved1;
        public byte Reserved2;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AiResourceHealthCountNativeOutput
    {
        public int Managed;
        public int Sleeping;
        public int Blocked;
        public int ServiceManaged;
        public int TaskManaged;
        public int DriverManaged;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_resource_classify_bom(
        [In] byte[]? bytes,
        nuint len);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_ai_resource_classify_action_kind(
        int scope,
        [MarshalAs(UnmanagedType.LPWStr)] string? text);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_resource_evaluate_tick_gates(
        ref AiResourceTickGateNativeInput input);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_resource_adjust_forecast_cadence(
        int maintenanceIntervalSeconds,
        int learnedHours,
        byte expectsActivitySoon);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_resource_allow_safe_maintenance_window(
        byte pendingManagedTrial,
        byte hadPendingFeedback,
        byte powerTelemetryComparable,
        byte comparableQuietSample,
        byte decisionAllowed,
        byte expectsActivitySoon,
        byte hasStableMeasuredPressure);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_resource_is_cached_probe_fresh(
        long expiresUtcTicks,
        long nowUtcTicks,
        long maxLifetimeTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_resource_should_run_deep_scan(
        long lastScanUtcTicks,
        long nowUtcTicks,
        long intervalTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_resource_adaptive_scan_interval_ticks(
        long baseIntervalTicks,
        double lastScanMs,
        out long outTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_resource_should_skip_health_write(
        byte hasPrevious,
        byte fingerprintEqual,
        long lastWriteUtcTicks,
        long nowUtcTicks,
        long minIntervalTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_resource_aggregate_health_counts(
        ref AiResourceHealthCountNativeInput input,
        out AiResourceHealthCountNativeOutput output);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_ai_resource_short_task_start_index(
        [MarshalAs(UnmanagedType.LPWStr)] string? path);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_telemetry_bridge_step_io_failure(
        int currentFailures,
        out int nextFailures);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_telemetry_bridge_is_snapshot_fresh(
        long lastWriteUtcTicks,
        long nowUtcTicks,
        long maxAgeTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_telemetry_bridge_validate_snapshot_read(
        byte elevated,
        long lastWriteUtcTicks,
        long nowUtcTicks,
        long maxAgeTicks,
        byte requireCurrentVersion,
        byte hasSchemaVersion,
        int schemaVersion,
        [MarshalAs(UnmanagedType.LPWStr)] string? bridgeVersion,
        [MarshalAs(UnmanagedType.LPWStr)] string? currentVersion);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_telemetry_bridge_retry_backoff_ms(
        int attempt,
        int maxAttempts);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_telemetry_bridge_registration_matches(
        [MarshalAs(UnmanagedType.LPWStr)] string? actual,
        [MarshalAs(UnmanagedType.LPWStr)] string? expected);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_telemetry_bridge_should_attempt_registration_replacement(
        [MarshalAs(UnmanagedType.LPWStr)] string? current,
        [MarshalAs(UnmanagedType.LPWStr)] string? expected);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_telemetry_bridge_evaluate_task_gate(
        byte taskCreatedThisCall,
        byte querySucceeded,
        byte stopSucceeded);

    internal static bool TryAiResourceClassifyBom(byte[] bytes, out int bomKind)
    {
        bomKind = 0;
        if (!AiResourceTelemetryAvailable)
            return false;
        try
        {
            int rc = spanky_ai_resource_classify_bom(bytes, (nuint)bytes.Length);
            if (rc is < 0 or > 5)
                return false;
            bomKind = rc;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceTelemetryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiResourceClassifyActionKind(int scope, string text, out string actionKind)
    {
        actionKind = "automatic opt-out";
        if (!AiResourceTelemetryAvailable)
            return false;
        try
        {
            int rc = spanky_ai_resource_classify_action_kind(scope, text);
            switch (rc)
            {
                case 0: actionKind = "automatic opt-out"; return true;
                case 1: actionKind = "AI restore"; return true;
                case 2: actionKind = "external override"; return true;
                case 3: actionKind = "ownership recovered"; return true;
                default: return false;
            }
        }
        catch (EntryPointNotFoundException) { _aiResourceTelemetryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiResourceEvaluateTickGates(
        AiResourceTickGateNativeInput input,
        out int gateMask)
    {
        gateMask = 0;
        if (!AiResourceTelemetryAvailable)
            return false;
        try
        {
            int rc = spanky_ai_resource_evaluate_tick_gates(ref input);
            if (rc < 0)
                return false;
            gateMask = rc;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceTelemetryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiResourceAdjustForecastCadence(
        int maintenanceIntervalSeconds,
        int learnedHours,
        bool expectsActivitySoon,
        out int adjustedSeconds)
    {
        adjustedSeconds = maintenanceIntervalSeconds;
        if (!AiResourceTelemetryAvailable)
            return false;
        try
        {
            int rc = spanky_ai_resource_adjust_forecast_cadence(
                maintenanceIntervalSeconds,
                learnedHours,
                (byte)(expectsActivitySoon ? 1 : 0));
            if (rc < 0)
                return false;
            adjustedSeconds = rc;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceTelemetryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }


}
