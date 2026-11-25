using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

// Two reusable process-time dictionaries avoid allocating and copying a map
// for every performance measurement window.
internal sealed class ProcessSamplingHistory : IDisposable
{
    private readonly record struct NamedCpuTime(TimeSpan Cpu, string ProcessName);
    private Dictionary<int, NamedCpuTime> _previous = new();
    private Dictionary<int, NamedCpuTime> _next = new();
    private RustNativeCore.ProcessCpuHistoryHandle? _native;
    private bool _nativeDisabled;
    private byte[] _retained = Array.Empty<byte>();
    private int _preparedRowCount;
    private ulong _preparationId;

    internal bool IsNative => _native is not null;

    internal IReadOnlyList<RustNativeCore.ProcessCpuSnapshotRow>? BeginSnapshot()
    {
        if (_native is null && !_nativeDisabled)
        {
            _native = RustNativeCore.CreateProcessCpuHistory();
            if (_native is null)
                _nativeDisabled = true;
        }

        if (_native is not null)
        {
            if (!RustNativeCore.TryReadProcessCpuHistorySnapshot(
                    _native, out var rows, out _preparationId) || rows is null)
                return null;
            _preparedRowCount = rows.Count;
            int retainedLength = _preparedRowCount / 8 + (_preparedRowCount % 8 == 0 ? 0 : 1);
            if (_retained.Length != retainedLength)
                _retained = new byte[retainedLength];
            else if (retainedLength != 0)
                Array.Clear(_retained, 0, retainedLength);
            return rows;
        }

        var snapshot = RustNativeCore.TryGetProcessCpuSnapshot(includeThreadCounts: false);
        if (snapshot is null)
            return null;
        _next.Clear();
        var result = new List<RustNativeCore.ProcessCpuSnapshotRow>(snapshot.Count);
        for (int index = 0; index < snapshot.Count; index++)
        {
            var process = snapshot[index];
            result.Add(new(index, process.Name, process.Id, process.WorkingSetBytes,
                process.CpuTicks, process.ThreadCount, process.WorkingSetReadable,
                process.CpuReadable, -1));
        }
        return result;
    }

    internal bool TryGetPrevious(RustNativeCore.ProcessCpuSnapshotRow process, out TimeSpan cpu)
    {
        if (_native is not null)
        {
            bool found = process.PreviousCpuTicks >= 0;
            cpu = found ? TimeSpan.FromTicks(process.PreviousCpuTicks) : default;
            return found;
        }
        return TryGet(process.Id, process.Name, out cpu);
    }

    internal void Record(RustNativeCore.ProcessCpuSnapshotRow process)
    {
        if (_native is not null)
        {
            _retained[process.Index / 8] |= (byte)(1u << (process.Index % 8));
            return;
        }
        _next[process.Id] = new NamedCpuTime(
            TimeSpan.FromTicks((long)Math.Min(process.CpuTicks, (ulong)long.MaxValue)),
            process.Name);
    }

    internal bool Commit()
    {
        if (_native is not null)
        {
            return RustNativeCore.TryCommitProcessCpuHistory(
                _native, _preparationId, _retained, _preparedRowCount);
        }
        (_previous, _next) = (_next, _previous);
        return true;
    }

    // Native PID reuse must not import CPU deltas from a DIFFERENT executable.
    // No extra process handles or StartTime reads are needed for the name gate.
    private bool TryGet(int pid, string name, out TimeSpan cpu)
    {
        bool found = _previous.TryGetValue(pid, out var sample) &&
            string.Equals(sample.ProcessName, name, StringComparison.OrdinalIgnoreCase);
        cpu = found ? sample.Cpu : default;
        return found;
    }

    public void Dispose()
    {
        _native?.Dispose();
        _native = null;
    }
}

internal static class ProcessSnapshotCleanup
{
    internal static TResult Inspect<T, TResult>(Func<T[]> acquire, Func<T[], TResult> inspect)
        where T : IDisposable
    {
        T[] resources = acquire();
        try { return inspect(resources); }
        finally { DisposeAll(resources); }
    }

    internal static async Task InspectAsync<T>(Func<T[]> acquire, Func<T[], Task> inspect)
        where T : IDisposable
    {
        T[] resources = acquire();
        try { await inspect(resources).ConfigureAwait(false); }
        finally { DisposeAll(resources); }
    }

    internal static async Task<TResult> InspectAsync<T, TResult>(
        Func<T[]> acquire, Func<T[], Task<TResult>> inspect) where T : IDisposable
    {
        T[] resources = acquire();
        try { return await inspect(resources).ConfigureAwait(false); }
        finally { DisposeAll(resources); }
    }

    // Cleanup ALL enumerated handles even if the consumer short-circuits,
    // encounters access denied or cancels halfway through a process snapshot.
    internal static void DisposeAll<T>(T[] resources) where T : IDisposable
    {
        foreach (T resource in resources)
        {
            try { resource.Dispose(); }
            catch { /* Keep releasing the remaining native resources. */ }
        }
    }
}
