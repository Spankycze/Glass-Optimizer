using System;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class CrashLoopGuardService
{

    public static bool BeginStartupPhase(string version, System.Diagnostics.Stopwatch perf, StartupState? previous, long registryReadMs, bool legacyFallback, long fallbackMs, int failures)
    {
        if (RustNativeCore.TryEvaluateCrashLoop(version, previous, ForcedForRun, out int nativeFailures, out bool nativeSafeMode))
        {
            failures = nativeFailures;
            SafeMode = nativeSafeMode;
        }
        else
        {
            if (previous != null && string.Equals(previous.Version, version, StringComparison.OrdinalIgnoreCase))
            {
                bool previousIncomplete = !previous.LastCompleteUtc.HasValue || previous.LastCompleteUtc.Value < previous.LastStartUtc;
                failures = previousIncomplete ? previous.ConsecutiveFailures + 1 : 0;
            }

            SafeMode = ForcedForRun || failures >= 3;
        }

        var state = new StartupState(version, failures, DateTime.UtcNow, previous?.LastCompleteUtc);
        long writeStart = perf.ElapsedMilliseconds;
        bool registryWritten = TryWriteRegistryState(state);
        if (!registryWritten)
        {
            Directory.CreateDirectory(LogService.Root);
            AtomicFileService.WriteText(
                FilePath,
                JsonSerializer.Serialize(state, OptimizerJsonContext.Default.StartupState));
        }
        long writeMs = perf.ElapsedMilliseconds - writeStart;

        StartupDiagnostics.BufferInfo($"CrashLoop failures={failures} safeMode={SafeMode}");
        StartupDiagnostics.BufferInfo(
            $"CRASHLOOP_BEGIN_PHASE registryReadMs={registryReadMs} fallbackMs={fallbackMs} writeMs={writeMs} source={(legacyFallback ? "legacy" : "registry")} totalMs={perf.ElapsedMilliseconds}");
        return SafeMode;
    }
}
