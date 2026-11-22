namespace SpankyhoOptimizer.Services;

/// <summary>
/// NativeCore-only active fan RPM averaging. Without the native core no
/// readback average is reported (false), so the caller's under-target voting
/// never acts on a managed re-implementation.
/// </summary>
internal static class FanRpmReadbackPolicy
{
    // Do not allocate a filtered array/LINQ iterator in the fan agent's 1-5s loop.
    internal static bool TryAverageActive(int[]? rpms, out double average) =>
        RustNativeCore.TryFanRpmAverageActive(rpms, out average);
}