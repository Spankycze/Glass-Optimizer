using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal static bool TryAiResourceAllowSafeMaintenanceWindow(
        bool pendingManagedTrial,
        bool hadPendingFeedback,
        bool powerTelemetryComparable,
        bool comparableQuietSample,
        bool decisionAllowed,
        bool expectsActivitySoon,
        bool hasStableMeasuredPressure,
        out bool allowed)
    {
        allowed = false;
        if (!AiResourceTelemetryAvailable)
            return false;
        try
        {
            int rc = spanky_ai_resource_allow_safe_maintenance_window(
                (byte)(pendingManagedTrial ? 1 : 0),
                (byte)(hadPendingFeedback ? 1 : 0),
                (byte)(powerTelemetryComparable ? 1 : 0),
                (byte)(comparableQuietSample ? 1 : 0),
                (byte)(decisionAllowed ? 1 : 0),
                (byte)(expectsActivitySoon ? 1 : 0),
                (byte)(hasStableMeasuredPressure ? 1 : 0));
            if (rc is not (0 or 1))
                return false;
            allowed = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceTelemetryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiResourceIsCachedProbeFresh(
        DateTime expiresUtc,
        DateTime nowUtc,
        TimeSpan maxLifetime,
        out bool fresh)
    {
        fresh = false;
        if (!AiResourceTelemetryAvailable)
            return false;
        try
        {
            int rc = spanky_ai_resource_is_cached_probe_fresh(
                expiresUtc.Ticks, nowUtc.Ticks, maxLifetime.Ticks);
            if (rc is not (0 or 1))
                return false;
            fresh = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceTelemetryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiResourceShouldRunDeepScan(
        DateTime lastScanUtc,
        DateTime nowUtc,
        TimeSpan interval,
        out bool shouldRun)
    {
        shouldRun = false;
        if (!AiResourceTelemetryAvailable)
            return false;
        try
        {
            int rc = spanky_ai_resource_should_run_deep_scan(
                lastScanUtc.Ticks, nowUtc.Ticks, interval.Ticks);
            if (rc is not (0 or 1))
                return false;
            shouldRun = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceTelemetryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiResourceAdaptiveScanInterval(
        TimeSpan baseInterval,
        double lastScanMs,
        out TimeSpan scaledInterval)
    {
        scaledInterval = baseInterval;
        if (!AiResourceTelemetryAvailable)
            return false;
        try
        {
            if (spanky_ai_resource_adaptive_scan_interval_ticks(
                    baseInterval.Ticks, lastScanMs, out long outTicks) != 1)
                return false;
            scaledInterval = TimeSpan.FromTicks(outTicks);
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceTelemetryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiResourceShouldSkipHealthWrite(
        bool hasPrevious,
        bool fingerprintEqual,
        DateTime lastWriteUtc,
        DateTime nowUtc,
        TimeSpan minInterval,
        out bool shouldSkip)
    {
        shouldSkip = false;
        if (!AiResourceTelemetryAvailable)
            return false;
        try
        {
            int rc = spanky_ai_resource_should_skip_health_write(
                (byte)(hasPrevious ? 1 : 0),
                (byte)(fingerprintEqual ? 1 : 0),
                lastWriteUtc.Ticks,
                nowUtc.Ticks,
                minInterval.Ticks);
            if (rc is not (0 or 1))
                return false;
            shouldSkip = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceTelemetryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiResourceAggregateHealthCounts(
        AiResourceHealthCountNativeInput input,
        out AiResourceHealthCountNativeOutput output)
    {
        output = default;
        if (!AiResourceTelemetryAvailable)
            return false;
        try
        {
            return spanky_ai_resource_aggregate_health_counts(ref input, out output) == 1;
        }
        catch (EntryPointNotFoundException) { _aiResourceTelemetryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiResourceShortTaskStartIndex(string path, out int startIndex)
    {
        startIndex = 0;
        if (!AiResourceTelemetryAvailable)
            return false;
        try
        {
            int rc = spanky_ai_resource_short_task_start_index(path);
            if (rc < 0 || rc > path.Length)
                return false;
            startIndex = rc;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceTelemetryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryTelemetryBridgeStepIoFailure(
        int currentFailures,
        out int nextFailures,
        out bool shouldLog)
    {
        nextFailures = currentFailures;
        shouldLog = false;
        if (!AiResourceTelemetryAvailable)
            return false;
        try
        {
            int rc = spanky_telemetry_bridge_step_io_failure(currentFailures, out nextFailures);
            if (rc is not (0 or 1))
                return false;
            shouldLog = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceTelemetryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryTelemetryBridgeIsSnapshotFresh(
        DateTime lastWriteUtc,
        DateTime nowUtc,
        TimeSpan maxAge,
        out bool fresh)
    {
        fresh = false;
        if (!AiResourceTelemetryAvailable)
            return false;
        try
        {
            int rc = spanky_telemetry_bridge_is_snapshot_fresh(
                lastWriteUtc.Ticks, nowUtc.Ticks, maxAge.Ticks);
            if (rc is not (0 or 1))
                return false;
            fresh = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceTelemetryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryTelemetryBridgeValidateSnapshotRead(
        bool elevated,
        DateTime lastWriteUtc,
        DateTime nowUtc,
        TimeSpan maxAge,
        bool requireCurrentVersion,
        int? schemaVersion,
        string? bridgeVersion,
        string currentVersion,
        out bool valid)
    {
        valid = false;
        if (!AiResourceTelemetryAvailable)
            return false;
        try
        {
            int rc = spanky_telemetry_bridge_validate_snapshot_read(
                (byte)(elevated ? 1 : 0),
                lastWriteUtc.Ticks,
                nowUtc.Ticks,
                maxAge.Ticks,
                (byte)(requireCurrentVersion ? 1 : 0),
                (byte)(schemaVersion.HasValue ? 1 : 0),
                schemaVersion ?? 0,
                bridgeVersion,
                currentVersion);
            if (rc is not (0 or 1))
                return false;
            valid = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceTelemetryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryTelemetryBridgeRetryBackoffMs(
        int attempt,
        int maxAttempts,
        out int backoffMs)
    {
        backoffMs = 0;
        if (!AiResourceTelemetryAvailable)
            return false;
        try
        {
            int rc = spanky_telemetry_bridge_retry_backoff_ms(attempt, maxAttempts);
            if (rc < 0)
                return false;
            backoffMs = rc;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceTelemetryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryTelemetryBridgeRegistrationMatches(
        string actual,
        string expected,
        out bool matches)
    {
        matches = false;
        if (!AiResourceTelemetryAvailable)
            return false;
        try
        {
            int rc = spanky_telemetry_bridge_registration_matches(actual, expected);
            if (rc is not (0 or 1))
                return false;
            matches = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceTelemetryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryTelemetryBridgeShouldAttemptRegistrationReplacement(
        string? current,
        string expected,
        out bool shouldAttempt)
    {
        shouldAttempt = false;
        if (!AiResourceTelemetryAvailable)
            return false;
        try
        {
            int rc = spanky_telemetry_bridge_should_attempt_registration_replacement(
                current, expected);
            if (rc is not (0 or 1))
                return false;
            shouldAttempt = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceTelemetryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryTelemetryBridgeEvaluateTaskGate(
        bool taskCreatedThisCall,
        bool querySucceeded,
        bool stopSucceeded,
        out int gateMask)
    {
        gateMask = 0;
        if (!AiResourceTelemetryAvailable)
            return false;
        try
        {
            int rc = spanky_telemetry_bridge_evaluate_task_gate(
                (byte)(taskCreatedThisCall ? 1 : 0),
                (byte)(querySucceeded ? 1 : 0),
                (byte)(stopSucceeded ? 1 : 0));
            if (rc < 0)
                return false;
            gateMask = rc;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceTelemetryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
