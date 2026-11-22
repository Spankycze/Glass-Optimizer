using System;

namespace SpankyhoOptimizer.Services;

// Rust owns CPU totals, component identity and stable top-two selection. The
// SafeHandle finalizer releases it for existing callers that do not use Dispose.
internal sealed class PerformanceProcessAccumulator
{
    private readonly object _gate = new();
    private readonly RustNativeCore.CandidateAccumulatorHandle? _native = RustNativeCore.CreateAiCandidateAccumulator();
    private bool _valid = true;

    internal void Reset()
    {
        lock (_gate)
            _valid = RustNativeCore.TryResetAiCandidateAccumulator(_native);
    }

    internal void Add(int pid, string name, double cpuPercent, bool isObservedComponent)
    {
        lock (_gate)
            _valid = _valid && RustNativeCore.TryAddAiCandidateProcess(_native, pid, name, cpuPercent, isObservedComponent);
    }

    // A failed call poisons this sample until Reset. Native NaN/Infinity totals
    // are preserved; unavailable native evidence is never represented as zero.
    internal bool IsValid
    {
        get
        {
            lock (_gate)
                return _valid = _valid && RustNativeCore.TryGetAiCandidateTotal(_native, out _);
        }
    }

    internal double TotalCpu
    {
        get
        {
            lock (_gate)
            {
                if (_valid && RustNativeCore.TryGetAiCandidateTotal(_native, out double total))
                    return total;
                _valid = false;
                return double.NaN;
            }
        }
    }

    internal ForegroundCpuSelectionResult SelectForeground()
    {
        lock (_gate)
        {
            if (_valid && RustNativeCore.TrySelectAiCandidateForeground(_native, out var result))
                return result;
            _valid = false;
            return new(string.Empty, double.NaN);
        }
    }

    internal string GetObservedComponents()
    {
        lock (_gate)
        {
            if (_valid && RustNativeCore.TryGetAiCandidateComponents(_native, out string components))
                return components;
            _valid = false;
            return string.Empty;
        }
    }
}
