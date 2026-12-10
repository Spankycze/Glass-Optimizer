using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

internal static partial class GpuNvmlUsageService
{

    internal static double? TryReadPhase()
    {
        lock (Gate)
        {
            // The native provider owns the probe cooldown and the stale-handle
            // recovery, so a trusted 0 answer is final: it must not start a
            // second initialization here. -1 is the only "fall back" signal.
            int native = RustNativeCore.TryReadNvmlUtilization(out uint nativePercent);
            if (native >= 0) return native == 1 ? nativePercent : (double?)null;
            if (!EnsureReady()) return null;
            try
            {
                if (GetRates(_device, out var value) == 0 && value.Gpu <= 100)
                {
                    _consecutiveRateFailures = 0;
                    return value.Gpu;
                }
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            catch (BadImageFormatException) { }
            // Three consecutive driver read failures indicate a stale native
            // NVML handle. Shut down the optional provider once, then retry
            // initialization after the same 60s cooldown. Until then the
            // unchanged PDH fallback continues to provide GPU utilization.
            if (ShouldRecoverAfterRateFailures(++_consecutiveRateFailures))
            {
                try { _ = Shutdown(); }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
                catch (BadImageFormatException) { }
                _ready = false;
                _device = IntPtr.Zero;
                _lastProbeTicks = Stopwatch.GetTimestamp();
                _consecutiveRateFailures = 0;
            }
            return null; // No fabricated 0%: use Windows PDH fallback.
        }
    }
}

