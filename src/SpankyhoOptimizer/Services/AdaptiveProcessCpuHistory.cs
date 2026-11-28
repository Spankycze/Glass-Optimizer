using System;
using System.Collections.Generic;

namespace SpankyhoOptimizer.Services;

internal readonly record struct AdaptiveProcessCpuSample(TimeSpan Cpu, string Name);

internal sealed class AdaptiveProcessCpuHistory : IDisposable
{
    private readonly record struct NamedCpuTime(TimeSpan Cpu, string ProcessName);
    private Dictionary<int, NamedCpuTime> _previous = new(384);
    private Dictionary<int, NamedCpuTime> _next = new(384);
    private RustNativeCore.ProcessCpuHistoryHandle? _native;
    private bool _nativeDisabled;
    private byte[] _retained = Array.Empty<byte>();
    private RustNativeCore.AdaptiveProcessLoadTarget[] _loadTargets = Array.Empty<RustNativeCore.AdaptiveProcessLoadTarget>();
    private int _preparedRowCount;
    private ulong _preparationId;

    internal bool IsNative => _native is not null;

    internal bool TryBeginLoadSummary(
        bool comparableCpuWindow, bool refreshProcessNames, int foregroundPid,
        double elapsedSeconds, int logicalProcessors,
        out RustNativeCore.AdaptiveProcessLoadSummary summary)
    {
        summary = default!;
        if (_native is null && !_nativeDisabled)
        {
            _native = RustNativeCore.CreateAdaptiveProcessCpuHistory();
            if (_native is null)
                _nativeDisabled = true;
        }
        if (_native is null)
            return false;
        if (!RustNativeCore.TryReadAdaptiveProcessLoadSummary(
                _native, comparableCpuWindow, refreshProcessNames, foregroundPid,
                elapsedSeconds, logicalProcessors, _retained, _loadTargets,
                out summary, out _preparationId))
            return false;
        _preparedRowCount = summary.ProcessCount;
        _retained = summary.RetainedMask;
        _loadTargets = summary.Targets;
        return true;
    }

    internal IReadOnlyList<RustNativeCore.AdaptiveProcessCpuSnapshotRow>? BeginSnapshot(
        bool comparableCpuWindow, bool refreshProcessNames, int foregroundPid)
    {
        if (_native is null && !_nativeDisabled)
        {
            _native = RustNativeCore.CreateAdaptiveProcessCpuHistory();
            if (_native is null)
                _nativeDisabled = true;
        }

        if (_native is not null)
        {
            if (!RustNativeCore.TryReadAdaptiveProcessCpuSnapshot(
                    _native, comparableCpuWindow, refreshProcessNames, foregroundPid,
                    out var rows, out _preparationId) || rows is null)
                return null;
            _preparedRowCount = rows.Count;
            int retainedLength = _preparedRowCount / 8 + (_preparedRowCount % 8 == 0 ? 0 : 1);
            if (_retained.Length != retainedLength)
                _retained = new byte[retainedLength];
            else if (retainedLength != 0)
                Array.Clear(_retained, 0, retainedLength);
            return rows;
        }

        _next.Clear();
        var snapshot = RustNativeCore.TryGetProcessCpuSnapshot();
        if (snapshot is null)
            return null;
        var result = new List<RustNativeCore.AdaptiveProcessCpuSnapshotRow>(snapshot.Count);
        for (int index = 0; index < snapshot.Count; index++)
        {
            var process = snapshot[index];
            NamedCpuTime previous = default;
            bool previouslySeen = comparableCpuWindow &&
                _previous.TryGetValue(process.Id, out previous);
            bool reuseName = process.Id != foregroundPid && previouslySeen &&
                !refreshProcessNames && !string.IsNullOrEmpty(previous.ProcessName);
            string name = reuseName ? previous.ProcessName : process.Name;
            bool cpuKnown = process.CpuReadable && process.CpuTicks <= (ulong)long.MaxValue;
            TimeSpan cpu = cpuKnown ? TimeSpan.FromTicks((long)process.CpuTicks) : default;
            if (!cpuKnown && reuseName)
            {
                name = process.Name;
                reuseName = false;
            }
            if (cpuKnown && reuseName && cpu < previous.Cpu)
            {
                name = process.Name;
                reuseName = false;
            }
            result.Add(new(index, name, process.Id, process.WorkingSetBytes,
                process.CpuTicks, process.ThreadCount, process.WorkingSetReadable,
                process.CpuReadable, previouslySeen ? previous.Cpu.Ticks : -1, reuseName));
        }
        return result;
    }

    internal void Record(RustNativeCore.AdaptiveProcessCpuSnapshotRow process)
    {
        if (_native is not null)
        {
            _retained[process.Index / 8] |= (byte)(1u << (process.Index % 8));
            return;
        }
        if (process.CpuReadable && process.CpuTicks <= (ulong)long.MaxValue)
        {
            _next[process.Id] = new NamedCpuTime(
                TimeSpan.FromTicks((long)process.CpuTicks), process.Name);
        }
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

    internal void Reset()
    {
        if (_native is not null)
        {
            if (RustNativeCore.TryResetProcessCpuHistory(_native))
                return;
            _native.Dispose();
            _native = null;
            _nativeDisabled = true;
        }
        _previous.Clear();
        _next.Clear();
        _preparedRowCount = 0;
        _preparationId = 0;
    }

    public void Dispose()
    {
        _native?.Dispose();
        _native = null;
    }
}
