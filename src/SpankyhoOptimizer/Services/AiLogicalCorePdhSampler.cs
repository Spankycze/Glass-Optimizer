namespace SpankyhoOptimizer.Services;

internal static class AiLogicalCorePdhSampler
{
    internal readonly record struct Peak(double Percent, string LogicalProcessor);

    internal static Peak? TryRead() =>
        RustNativeCore.TryReadLogicalCpuPeak(out double percent, out string name)
            ? new Peak(percent, name)
            : null;

    internal static void Dispose() => RustNativeCore.DisposeLogicalCpuPdh();
}
