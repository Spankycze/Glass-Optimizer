using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static class ForegroundProcessProbe
{
    // The adaptive power sampler already owns a complete Process[] snapshot.
    // Read the active PID without opening a second Process handle; the sampler
    // resolves the name from that same snapshot, so no separate per-PID lookup
    // has to marshal the whole native process list again.
    public static int GetProcessId() => GetWindowIdentity().ProcessId;

    // Returns HWND + PID from a single pair of native reads. Switching
    // between two windows owned by the same browser PID invalidates the
    // adaptive CPU snapshot just like switching to another process.
    internal static (nint Handle, int ProcessId) GetWindowIdentity()
    {
        try
        {
            if (RustNativeCore.TryReadForegroundWindowIdentity(out nint nativeHwnd, out uint nativePid))
                return nativePid <= int.MaxValue ? (nativeHwnd, (int)nativePid) : default;
            return default;
        }
        catch { return default; }
    }

    // Read-only Win32 idle evidence. Missing session input telemetry must
    // NEVER be interpreted as user absence; in that case use the normal
    // process scan cadence. Unsigned arithmetic handles TickCount wrap.
    internal static bool IsUserInputIdleFor(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero || duration.TotalMilliseconds >= uint.MaxValue)
            return false;
        try
        {
            uint lastInputTick;
            if (!RustNativeCore.TryReadLastInputTick(out lastInputTick)) return false;
            uint currentTick = unchecked((uint)Environment.TickCount);
            return AiInputIdleEvidencePolicy.IsConfirmedIdle(
                currentTick, lastInputTick, duration);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or
            DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    // Compare the eliminated extra process-handle open with the already owned
    // CPU sampling snapshot. Read-only; no application settings are touched.
    internal static string RunSnapshotReuseSmoke()
    {
        Process[] processes = Process.GetProcesses();
        try
        {
            int pid = Environment.ProcessId;
            string? cachedName = null;
            foreach (Process candidate in processes)
                if (candidate.Id == pid) { cachedName = candidate.ProcessName; break; }
            if (string.IsNullOrWhiteSpace(cachedName))
                throw new InvalidOperationException("Current process missing from native snapshot.");
            const int iterations = 192;
            long before = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            for (int i = 0; i < iterations; i++)
            {
                using Process extraHandle = Process.GetProcessById(pid);
                if (!string.Equals(extraHandle.ProcessName, cachedName, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Process name mismatch.");
            }
            double extraOpenMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            long extraOpenBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            before = GC.GetAllocatedBytesForCurrentThread();
            started = Stopwatch.GetTimestamp();
            for (int i = 0; i < iterations; i++)
            {
                // The optimized path assigned this same name while already
                // enumerating Process[] for EPP workload/game detection.
                string reused = cachedName;
                GC.KeepAlive(reused);
            }
            double reuseMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            long reuseBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            return $"ADAPTIVE_FOREGROUND_REUSE_SMOKE_OK cycles={iterations} " +
                $"reopenMs={extraOpenMs:F3} reuseMs={reuseMs:F3} " +
                $"reopenAllocB={extraOpenBytes} reuseAllocB={reuseBytes} " +
                $"snapshotCount={processes.Length} sameName=true";
        }
        finally { ProcessSnapshotCleanup.DisposeAll(processes); }
    }

}
