namespace SpankyhoOptimizer.Services;

/// <summary>
/// Exact HWND/PID continuity for a foreground app CPU family, sampled from
/// the same existing process enumeration. A different window on the same
/// process or a changed process is not a comparable A/B/A workload.
/// NativeCore-only: without the native core the workload is not comparable.
/// </summary>
internal static class AiEppForegroundEvidencePolicy
{
    internal static bool IsComparable(
        (nint Handle, int ProcessId) before,
        (nint Handle, int ProcessId) after,
        bool nativeProcessFound, string? processName,
        double cpuPercent) =>
        RustNativeCore.TryAiEppForegroundIsComparable(
            (long)before.Handle, before.ProcessId, (long)after.Handle, after.ProcessId,
            nativeProcessFound, processName, cpuPercent, out bool comparable) && comparable;

    internal static string WorkloadKey((nint Handle, int ProcessId) identity,
        string processName) => identity.ProcessId + ":" + processName;
}