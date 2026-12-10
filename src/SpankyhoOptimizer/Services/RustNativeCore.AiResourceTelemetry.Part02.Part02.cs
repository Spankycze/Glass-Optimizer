using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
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
