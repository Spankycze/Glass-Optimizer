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
    private readonly record struct AdaptiveProcessSnapshotEntry(
        int Id, string Name, ulong CpuTicks, bool CpuReadable,
        long WorkingSetBytes, int ThreadCount, bool WorkingSetReadable);

    private double? ReadCachedWorkingSetMiB(
        AdaptiveProcessSnapshotEntry process, bool refresh, bool sameProcessCpuHistory,
        ref int nativeReads, ref int cacheHits)
    {
        int pid = process.Id;
        if (refresh)
        {
            double? value = process.WorkingSetReadable && process.WorkingSetBytes >= 0
                ? Math.Round(process.WorkingSetBytes / 1048576d, 2)
                : null;
            nativeReads++;
            if (_workingSetByPid.Count < 8)
                _workingSetByPid[pid] = value;
            return value;
        }
        if (sameProcessCpuHistory &&
            _workingSetByPid.TryGetValue(pid, out double? cached))
        {
            cacheHits++;
            return cached;
        }
        // A new PID or reset CPU counter must not inherit stale cached RAM.
        return null;
    }

    private ProcessLoadSample SampleProcessLoad(CancellationToken token, int foregroundPid)
    {
        var state = new SampleProcessLoadState();
        ProcessLoadSample? early = SampleProcessLoadScanPhase(state, token, foregroundPid);
        if (early != null) return early;
        return SampleProcessLoadReportPhase(state, token, foregroundPid);
    }
}
