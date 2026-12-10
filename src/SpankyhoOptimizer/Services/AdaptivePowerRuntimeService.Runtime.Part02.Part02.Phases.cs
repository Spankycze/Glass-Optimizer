using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AdaptivePowerRuntimeService
{

    internal static string RunProcessNameReuseSmokePhase()
    {
        var synthetic = new AdaptiveProcessCpuSample(TimeSpan.FromSeconds(4), "DiabloImmortal");
        if (!CanReuseProcessName(TimeSpan.FromSeconds(5), synthetic, false) ||
            CanReuseProcessName(TimeSpan.FromSeconds(3), synthetic, false) ||
            CanReuseProcessName(TimeSpan.FromSeconds(5), synthetic, true) ||
            CanReuseProcessName(TimeSpan.FromSeconds(5),
                new AdaptiveProcessCpuSample(TimeSpan.Zero, ""), false))
            throw new InvalidOperationException("PID name-cache reuse/refresh policy regressed.");

        const int rounds = 16;
        static (double Ms, long Bytes, int NativeReads, int Reused, int Snapshots)
            Measure(bool cache)
        {
            var previous = new Dictionary<int, AdaptiveProcessCpuSample>(256);
            var next = new Dictionary<int, AdaptiveProcessCpuSample>(256);
            int nativeReads = 0, reused = 0, snapshots = 0;
            long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            for (int round = 0; round < rounds; round++)
            {
                next.Clear();
                Process[] processes = Process.GetProcesses();
                try
                {
                    snapshots++;
                    foreach (Process process in processes)
                    {
                        try
                        {
                            int pid = process.Id;
                            TimeSpan cpu = process.TotalProcessorTime;
                            bool found = previous.TryGetValue(pid, out var prior);
                            bool reuse = cache && found &&
                                CanReuseProcessName(cpu, prior, (round & 3) == 3);
                            string name = reuse ? prior.Name : process.ProcessName;
                            if (reuse) reused++; else nativeReads++;
                            next[pid] = new AdaptiveProcessCpuSample(cpu, name);
                        }
                        catch (Exception ex) when (ex is InvalidOperationException or
                            System.ComponentModel.Win32Exception or NotSupportedException or ArgumentException) { }
                    }
                }
                finally { ProcessSnapshotCleanup.DisposeAll(processes); }
                (previous, next) = (next, previous);
            }
            return (Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                GC.GetAllocatedBytesForCurrentThread() - beforeBytes,
                nativeReads, reused, snapshots);
        }
        var before = Measure(false);
        var after = Measure(true);
        if (after.Reused <= 0 || after.NativeReads >= before.NativeReads ||
            after.Snapshots != rounds)
            throw new InvalidOperationException("Process name cache did not reduce native accesses.");
        return $"ADAPTIVE_PROCESS_NAME_REUSE_SMOKE_OK rounds={rounds} " +
            $"beforeNameReads={before.NativeReads} afterNameReads={after.NativeReads} " +
            $"reused={after.Reused} beforeMs={before.Ms:F3} afterMs={after.Ms:F3} " +
            $"beforeAllocatedB={before.Bytes} afterAllocatedB={after.Bytes} " +
            "newPid=fresh recycledPid=fresh periodicRefresh=4";
    }
}

