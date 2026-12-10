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


}
