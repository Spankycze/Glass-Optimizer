using System;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed record TweakVersionStatus(bool Supported, bool Tested, int CurrentBuild,
    int MinimumBuild, int TestedThroughBuild, string Message);

public static class TweakVersionMatrixService
{
    public const int OptimizerTestedThroughBuild = 26300;

    public static TweakVersionStatus Check(TweakDefinition tweak)
    {
        int current = Environment.OSVersion.Version.Build;
        if (RustNativeCore.TryCheckTweakVersionMatrix(
            current,
            tweak.MinWindowsBuild,
            OptimizerTestedThroughBuild,
            out var native))
        {
            bool supported = native.Supported != 0;
            bool tested = native.Tested != 0;
            int ceiling = native.TestedThroughBuild > 0 ? native.TestedThroughBuild : OptimizerTestedThroughBuild;
            string message = native.StatusCode switch
            {
                RustNativeCore.TweakVersionUnsupported => $"Vyžaduje Windows build {tweak.MinWindowsBuild}+.",
                RustNativeCore.TweakVersionSupportedTested => $"Kompatibilní s buildem {current}.",
                _ => $"Build {current} je novější než validační rozsah Optimizeru ({ceiling}); změna bude provedena jen po read-back ověření."
            };
            return new(supported, tested, current, tweak.MinWindowsBuild, ceiling, message);
        }

        if (current < tweak.MinWindowsBuild)
            return new(false, false, current, tweak.MinWindowsBuild, OptimizerTestedThroughBuild,
                $"Vyžaduje Windows build {tweak.MinWindowsBuild}+.");
        bool managedTested = current <= OptimizerTestedThroughBuild;
        return new(true, managedTested, current, tweak.MinWindowsBuild, OptimizerTestedThroughBuild,
            managedTested ? $"Kompatibilní s buildem {current}." : $"Build {current} je novější než validační rozsah Optimizeru ({OptimizerTestedThroughBuild}); změna bude provedena jen po read-back ověření.");
    }
}
