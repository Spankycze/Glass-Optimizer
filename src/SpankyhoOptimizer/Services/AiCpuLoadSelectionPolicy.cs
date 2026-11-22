namespace SpankyhoOptimizer.Services;

internal enum AiCpuLoadSource : byte { Unknown, Hardware, NativeProcesses }

/// <summary>
/// NativeCore-only CPU load validity, source selection and EMA smoothing.
/// Hardware telemetry can temporarily report NaN/Infinity or a bad range; never
/// poison the EMA or EPP decision with one broken sensor sample. Without the
/// native core no valid load is reported (0 / Unknown / false) and no smoothing
/// is applied, so callers defer any new power/scheduler choice.
/// </summary>
internal static class AiCpuLoadSelectionPolicy
{
    internal static double Select(double? hardwarePercent, double processPercent) =>
        RustNativeCore.TryAiCpuLoadSelect(hardwarePercent, processPercent, out double selected)
            ? selected
            : 0d;

    // Unknown native process evidence is not measured 0%. When hardware
    // telemetry also fails, callers must defer any new power/scheduler choice.
    internal static bool TrySelect(double? hardwarePercent, double processPercent,
        bool representativeNativeCoverage, out double selectedPercent)
        => TrySelect(hardwarePercent, processPercent,
            representativeNativeCoverage, out selectedPercent, out _);

    // Hardware and process-summed CPU are not directly comparable across a
    // provider transition. Report source changes without per-tick allocations.
    internal static bool TrySelect(double? hardwarePercent, double processPercent,
        bool representativeNativeCoverage, out double selectedPercent,
        out AiCpuLoadSource source) =>
        RustNativeCore.TryAiCpuLoadTrySelect(
            hardwarePercent, processPercent, representativeNativeCoverage,
            out selectedPercent, out source);

    internal static double Smooth(double previousLoad, double rawLoad,
        bool previouslyInitialized, AiCpuLoadSource previousSource,
        AiCpuLoadSource currentSource) =>
        RustNativeCore.TryAiCpuLoadSmooth(
            previousLoad, rawLoad, previouslyInitialized, previousSource, currentSource,
            out double smoothed)
            ? smoothed
            : rawLoad;

    internal static bool IsValid(double value) =>
        RustNativeCore.TryAiCpuLoadIsValid(value, out bool valid) && valid;
}