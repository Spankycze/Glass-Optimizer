namespace SpankyhoOptimizer.Services;

// Only reversible auto/manual Windows services can enter a new AI A/B/A trial.
// Also rejects any user/Windows start-mode change while reference A is live.
internal static class AiMaintenanceServiceStartPolicy
{
    // A missing or malformed SCM Start registry value MUST NOT be mistaken
    // for Demand Start=3. Unknown -1 is rejected by every admission and
    // restore-readback gate rather than giving AI false Windows ownership.
    internal static int NormalizeStartValue(object? raw)
    {
        if (RustNativeCore.TryAiServiceStartNormalize(raw, out int start))
            return start;
        return ManagedNormalizeStartValue(raw);
    }

    // Unknown SCM registry data is missing evidence, not proof Windows
    // restored or manually overrode an AI-disabled resource. Keep the
    // durable owner until a valid live mode can be read again.
    internal static bool MustRetainOwnerOnUnknownStart(int liveStart)
    {
        if (RustNativeCore.TryAiServiceStartRetainUnknown(liveStart, out bool retain))
            return retain;
        return ManagedMustRetainOwnerOnUnknownStart(liveStart);
    }

    internal static string? BlockReason(int liveStart, int? expectedOriginalStart)
    {
        if (RustNativeCore.TryAiServiceStartBlockReason(
                liveStart, expectedOriginalStart, out int reason))
        {
            return reason switch
            {
                1 => "service is not automatic or demand-start; trial blocked",
                2 => "service start mode changed externally during A/B/A",
                _ => null
            };
        }
        return ManagedBlockReason(liveStart, expectedOriginalStart);
    }

    internal static int ManagedNormalizeStartValue(object? raw) =>
        raw is int start && start is >= 0 and <= 4 ? start : -1;

    internal static bool ManagedMustRetainOwnerOnUnknownStart(int liveStart) =>
        liveStart is < 0 or > 4;

    internal static string? ManagedBlockReason(int liveStart, int? expectedOriginalStart)
    {
        if (liveStart is not (2 or 3))
            return "service is not automatic or demand-start; trial blocked";
        if (expectedOriginalStart is int original && liveStart != original)
            return "service start mode changed externally during A/B/A";
        return null;
    }
}
