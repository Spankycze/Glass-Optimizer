using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class AiSchedulerAutoEvidenceService
{
    // Called from the existing FanAgent tick even when AI is OFF, so an
    // in-flight sample can be invalidated without a new timer or observer.
    internal static void QueueIfDue(bool enabled, double cpuLoad, bool gameActive)
    {
        bool admitted = IsEligible(enabled, cpuLoad, gameActive);
        int generation;
        lock (EvidenceLock)
        {
            if (_admissionOpen != admitted)
            {
                _admissionOpen = admitted;
                _admissionGeneration++;
                if (!admitted)
                    _last = default;
            }
            generation = _admissionGeneration;
        }
        if (!admitted)
            return;
        long now = Stopwatch.GetTimestamp();
        if (!ShouldProbe(cpuLoad, gameActive,
                Interlocked.Read(ref _lastProbeTimestamp), now, Stopwatch.Frequency,
                Volatile.Read(ref _consecutiveIncompleteProbes)) ||
            Interlocked.CompareExchange(ref _running, 1, 0) != 0)
            return;
        Interlocked.Exchange(ref _lastProbeTimestamp, now);
        try
        {
            _ = Task.Run(() =>
            {
                Evidence result = default;
                try
                {
                    if (IsFreshQueuedProbe(now, Stopwatch.GetTimestamp(),
                            Stopwatch.Frequency) && IsCurrentAdmission(generation))
                        result = Probe(() => IsCurrentAdmission(generation));
                }
                catch (Exception)
                {
                    // Unsupported API or transient failure is optional.
                    // Do not add per-tick production diagnostic overhead.
                }
                finally
                {
                    lock (EvidenceLock)
                    {
                        if (_admissionOpen && generation == _admissionGeneration)
                        {
                            if (HasCompleteNativeEvidence(result))
                            {
                                _last = result;
                                _consecutiveIncompleteProbes = 0;
                            }
                            else
                            {
                                // Never keep an old severe-jitter veto after a
                                // more recent probe could not substantiate it.
                                _last = default;
                                _consecutiveIncompleteProbes = Math.Min(
                                    MaximumQuickRetries + 1,
                                    _consecutiveIncompleteProbes + 1);
                            }
                        }
                    }
                    Volatile.Write(ref _running, 0);
                }
            });
        }
        catch (Exception)
        {
            Volatile.Write(ref _running, 0);
        }
    }

    internal static Evidence Probe(Func<bool>? mayContinue = null)
    {
        if (mayContinue is not null && !mayContinue())
            return default;
        (int count, int groups, int efficiencies) = ReadCpuSets();
        if (mayContinue is not null && !mayContinue())
            return default;
        (double p95, int samples, bool highRes) = MeasureWakeLatency(mayContinue);
        if (mayContinue is not null && !mayContinue())
            return default;
        return new Evidence(DateTime.UtcNow, count, groups, efficiencies,
            p95, samples, highRes);
    }

    private static (int Count, int Groups, int Efficiencies) ReadCpuSets()
    {
        if (RustNativeCore.TryReadCpuSetCounts(out int count, out int groups, out int efficiencies))
            return (count, groups, efficiencies);
        if (!GetSystemCpuSetInformation(null, 0, out uint length, 0, 0) &&
            Marshal.GetLastWin32Error() != 122)
            return (0, 0, 0);
        if (length < 32 || length > 256 * 1024)
            return (0, 0, 0);
        var bytes = new byte[length];
        if (!GetSystemCpuSetInformation(bytes, (uint)bytes.Length,
                out uint actual, 0, 0) || actual > bytes.Length)
            return (0, 0, 0);
        return ParseCpuSets(bytes.AsSpan(0, (int)actual));
    }

    // SYSTEM_CPU_SET_INFORMATION: variable Size; Type=CpuSet(0) uses
    // Id at offset8, Group at12, EfficiencyClass at18. Never use raw IDs
    // as affinity masks and never assume only one processor group.
    internal static (int Count, int Groups, int Efficiencies) ParseCpuSets(
        ReadOnlySpan<byte> buffer)
    {
        var groups = new HashSet<ushort>();
        var efficiencies = new HashSet<byte>();
        int count = 0;
        int offset = 0;
        while (offset <= buffer.Length - 8)
        {
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(offset));
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(offset + 4));
            if (size < 8 || size > buffer.Length - offset)
                return (0, 0, 0);
            if (type == 0)
            {
                if (size < 24)
                    return (0, 0, 0);
                groups.Add(BinaryPrimitives.ReadUInt16LittleEndian(buffer.Slice(offset + 12)));
                efficiencies.Add(buffer[offset + 18]);
                count++;
            }
            offset += (int)size;
        }
        return offset == buffer.Length ? (count, groups.Count, efficiencies.Count)
            : (0, 0, 0);
    }

    // Linear-interpolated sample p95 (R7): with 16 samples the old
    // nearest-rank method selected MAX and treated one isolated outlier as
    // sustained severe jitter. Two large tail samples remain significant.
    internal static double Percentile95Sorted(IReadOnlyList<double> sorted)
    {
        if (RustNativeCore.TrySchedulerEvidencePercentile95Sorted(sorted, out double percentile))
            return percentile;
        if (sorted.Count == 0)
            return double.NaN;
        double index = (sorted.Count - 1) * 0.95;
        int lower = (int)Math.Floor(index);
        int upper = (int)Math.Ceiling(index);
        double left = sorted[lower];
        double right = sorted[upper];
        if (!double.IsFinite(left) || !double.IsFinite(right) || right < left)
            return double.NaN;
        return left + (right - left) * (index - lower);
    }

    internal static bool WithinWakeProbeBudget(double elapsedMs)
    {
        if (RustNativeCore.TrySchedulerEvidenceWithinWakeProbeBudget(elapsedMs, out bool withinBudget))
            return withinBudget;
        return double.IsFinite(elapsedMs) && elapsedMs >= 0 && elapsedMs < WakeProbeBudgetMs;
    }

    internal static bool HasCompleteBoundedWakeEvidence(int samples, double elapsedMs)
    {
        if (RustNativeCore.TrySchedulerEvidenceHasCompleteBoundedWakeEvidence(
                samples, elapsedMs, out bool complete))
            return complete;
        return samples == WakeSampleCount && WithinWakeProbeBudget(elapsedMs);
    }

    private static (double P95Ms, int Samples, bool HighResolution) MeasureWakeLatency(
        Func<bool>? mayContinue)
    {
        // TIMER_MODIFY_STATE | SYNCHRONIZE = 0x00100002: least required access.
        // CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 0x2; no timer resolution tweak.
        bool nativeTimer = RustNativeCore.TryCreateHighResolutionWaitableTimer(out nint timer);
        if (!nativeTimer)
        {
            timer = CreateWaitableTimerEx(0, null, 0x2, 0x00100002);
            if (timer == 0)
                return (0, 0, false);
        }
        try
        {
            var jitter = new List<double>(WakeSampleCount);
            long started = Stopwatch.GetTimestamp();
            for (int i = 0; i < WakeSampleCount; i++)
            {
                // Bound total native wait time during abnormal OS scheduling
                // pressure; incomplete evidence can never block AI mutations.
                if (!WithinWakeProbeBudget(Stopwatch.GetElapsedTime(started).TotalMilliseconds) ||
                    mayContinue is not null && !mayContinue())
                    break;
                // Negative due time is relative, in 100ns ticks.
                long due = -50_000;
                long before = Stopwatch.GetTimestamp();
                bool scheduled = nativeTimer
                    ? RustNativeCore.TrySetWaitableTimer(timer, ref due)
                    : SetWaitableTimer(timer, ref due, 0, 0, 0, false);
                if (!scheduled)
                    break;
                bool signaled = nativeTimer
                    ? RustNativeCore.TryWaitWaitableTimer(timer, 60)
                    : WaitForSingleObject(timer, 60) == 0;
                if (!signaled)
                    break;
                if (mayContinue is not null && !mayContinue())
                    break;
                double elapsedMs = Stopwatch.GetElapsedTime(before).TotalMilliseconds;
                if (!double.IsFinite(elapsedMs) || elapsedMs < 0 || elapsedMs >= 60)
                    break;
                jitter.Add(Math.Max(0, elapsedMs - RequestedWakeMs));
            }
            if (!HasCompleteBoundedWakeEvidence(jitter.Count,
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds))
                // A completed but over-budget sample is NOT 16 valid samples.
                return (0, jitter.Count == WakeSampleCount ? 0 : jitter.Count, true);
            jitter.Sort();
            return (Percentile95Sorted(jitter), jitter.Count, true);
        }
        finally
        {
            if (nativeTimer)
                _ = RustNativeCore.TryCloseWaitableTimer(timer);
            else
                _ = CloseHandle(timer);
        }
    }
}
