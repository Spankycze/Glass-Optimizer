using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

// GPU-only read-only NVAPI telemetry, using the system-installed NVIDIA driver.
// Prefer this to NVML's larger native footprint on supported adapters. Both
// legacy NVML and Windows PDH remain fallback providers if anything fails.
// All unsafe-by-contract unmanaged calls are isolated behind validated ABI
// versions, a stable NVIDIA device handle and a single lock.
internal static partial class GpuNvapiUsageService
{

    internal static double? TryReadPhase()
    {
        lock (Gate)
        {
            if (!EnsureReady() || _getDynamicPstates == null) return null;
            try
            {
                Marshal.Copy(EmptyBuffer, 0, _buffer, BufferBytes);
                Marshal.WriteInt32(_buffer, DynamicPstatesBytes | NvapiVersion1);
                int status = _getDynamicPstates(_deviceHandle, _buffer);
                if (RustNativeCore.TryNvapiParsePstatesUtilization(
                    status, _buffer, BufferBytes, out bool nativeValid, out int nativePercent))
                {
                    if (nativeValid)
                    {
                        _failures = 0;
                        return nativePercent;
                    }
                }
                else if (status == 0 &&
                    (Marshal.ReadInt32(_buffer, 8) & 1) != 0)
                {
                    int percent = Marshal.ReadInt32(_buffer, 12);
                    if (percent is >= 0 and <= 100)
                    {
                        _failures = 0;
                        return percent;
                    }
                }
            }
            catch (Exception ex) when (ex is SEHException or InvalidOperationException)
            {
            }
            // A lost/invalidated native handle must not keep polling forever.
            RecordFailureAndRetireIfNeeded();
            return null;
        }
    }
}

