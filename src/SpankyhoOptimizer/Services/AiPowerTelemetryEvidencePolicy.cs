namespace SpankyhoOptimizer.Services;

// Production normalization for the existing AI Power Engine. Invalid optional
// hardware observations are treated as unavailable, NEVER as load demand.
// NativeCore-only: without the native core every observation is unusable.
internal static class AiPowerTelemetryEvidencePolicy
{
    internal static bool HasUsablePower(double? watts) =>
        RustNativeCore.TryAiPowerUsablePower(watts, out bool usable) && usable;

    internal static bool HasUsableClock(double? mhz) =>
        RustNativeCore.TryAiPowerUsableClock(mhz, out bool usable) && usable;

    internal static bool HasUsableConfidence(double value) =>
        RustNativeCore.TryAiPowerUsableConfidence(value, out bool usable) && usable;

    internal static bool HasUsableAnomaly(double value) =>
        RustNativeCore.TryAiPowerUsableAnomaly(value, out bool usable) && usable;

    internal static bool HasUsablePredictedTemperature(double value) =>
        RustNativeCore.TryAiPowerUsablePredictedTemperature(value, out bool usable) && usable;

    internal static bool HasUsableCpuTemperature(double? value) =>
        RustNativeCore.TryAiPowerUsableCpuTemperature(value, out bool usable) && usable;
}