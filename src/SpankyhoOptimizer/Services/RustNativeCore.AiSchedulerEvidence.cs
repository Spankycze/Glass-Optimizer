using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int AiSchedulerEvidenceAbi = 0x000D5700;
    private static int _aiSchedulerEvidenceAbi = -1;

    private const int SchedulerEligible = 0;
    private const int SchedulerFreshQueuedProbe = 1;
    private const int SchedulerShouldProbe = 2;
    private const int SchedulerWithinWakeBudget = 3;
    private const int SchedulerCompleteBoundedWakeEvidence = 4;
    private const int SchedulerCompleteNativeEvidence = 0;
    private const int SchedulerSevereJitter = 1;
    private const int SchedulerDeferNewPriorityTrial = 2;

    private static bool AiSchedulerEvidenceAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_aiSchedulerEvidenceAbi < 0)
                _aiSchedulerEvidenceAbi =
                    Version >= AiSchedulerEvidenceAbi ? 1 : 0;
            return _aiSchedulerEvidenceAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_scheduler_admission(
        int operation, byte a, double b, byte c, long d, long e, long f, int g);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_scheduler_evidence(
        int operation, long capturedTicks, byte capturedKind, long nowTicks, byte nowKind,
        int cpuSetCount, int processorGroups, int efficiencyClasses, double wakeJitterP95Ms,
        int wakeSamples, byte highResolutionTimerAvailable, byte ownedOrRestoredReference);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_scheduler_percentile95(
        [In] double[] values, uint count, out double result);

    private static bool TrySchedulerAdmission(
        int operation, byte a, double b, byte c, long d, long e, long f, int g,
        out bool decision)
    {
        decision = false;
        if (!AiSchedulerEvidenceAvailable)
            return false;
        try
        {
            int result = spanky_ai_scheduler_admission(operation, a, b, c, d, e, f, g);
            if (result is < 0 or > 1)
                return false;
            decision = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            _aiSchedulerEvidenceAbi = 0;
            return false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }

    private static bool TrySchedulerEvidence(
        int operation, DateTime capturedUtc, DateTime nowUtc, int cpuSetCount,
        int processorGroups, int efficiencyClasses, double wakeJitterP95Ms, int wakeSamples,
        bool highResolutionTimerAvailable, bool ownedOrRestoredReference, out bool decision)
    {
        decision = false;
        if (!AiSchedulerEvidenceAvailable)
            return false;
        try
        {
            int result = spanky_ai_scheduler_evidence(
                operation, capturedUtc.Ticks, (byte)capturedUtc.Kind,
                nowUtc.Ticks, (byte)nowUtc.Kind, cpuSetCount, processorGroups,
                efficiencyClasses, wakeJitterP95Ms, wakeSamples,
                (byte)(highResolutionTimerAvailable ? 1 : 0),
                (byte)(ownedOrRestoredReference ? 1 : 0));
            if (result is < 0 or > 1)
                return false;
            decision = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            _aiSchedulerEvidenceAbi = 0;
            return false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }

    internal static bool TrySchedulerEvidenceEligible(
        bool enabled, double cpuLoad, bool gameActive, out bool eligible) =>
        TrySchedulerAdmission(
            SchedulerEligible, (byte)(enabled ? 1 : 0), cpuLoad,
            (byte)(gameActive ? 1 : 0), 0, 0, 0, 0, out eligible);

    internal static bool TrySchedulerEvidenceFreshQueuedProbe(
        long queuedAt, long startedAt, long frequency, out bool fresh) =>
        TrySchedulerAdmission(
            SchedulerFreshQueuedProbe, 0, 0, 0, queuedAt, startedAt, frequency, 0, out fresh);

    internal static bool TrySchedulerEvidenceShouldProbe(
        double cpuLoad, bool gameActive, long lastTimestamp, long currentTimestamp,
        long frequency, int consecutiveIncompleteProbes, out bool shouldProbe) =>
        TrySchedulerAdmission(
            SchedulerShouldProbe, 1, cpuLoad, (byte)(gameActive ? 1 : 0),
            lastTimestamp, currentTimestamp, frequency, consecutiveIncompleteProbes,
            out shouldProbe);

    internal static bool TrySchedulerEvidenceWithinWakeProbeBudget(
        double elapsedMs, out bool withinBudget) =>
        TrySchedulerAdmission(
            SchedulerWithinWakeBudget, 0, elapsedMs, 0, 0, 0, 0, 0, out withinBudget);

    internal static bool TrySchedulerEvidenceHasCompleteBoundedWakeEvidence(
        int samples, double elapsedMs, out bool complete) =>
        TrySchedulerAdmission(
            SchedulerCompleteBoundedWakeEvidence, 0, elapsedMs, 0, 0, 0, 0, samples, out complete);

    internal static bool TrySchedulerEvidenceHasCompleteNativeEvidence(
        DateTime capturedUtc, int cpuSetCount, int processorGroups, int efficiencyClasses,
        double wakeJitterP95Ms, int wakeSamples, bool highResolutionTimerAvailable,
        out bool complete) =>
        TrySchedulerEvidence(
            SchedulerCompleteNativeEvidence, capturedUtc, default, cpuSetCount,
            processorGroups, efficiencyClasses, wakeJitterP95Ms, wakeSamples,
            highResolutionTimerAvailable, false, out complete);

    internal static bool TrySchedulerEvidenceSevereJitter(
        DateTime capturedUtc, DateTime nowUtc, int cpuSetCount, int processorGroups,
        int efficiencyClasses, double wakeJitterP95Ms, int wakeSamples,
        bool highResolutionTimerAvailable, out bool severe) =>
        TrySchedulerEvidence(
            SchedulerSevereJitter, capturedUtc, nowUtc, cpuSetCount, processorGroups,
            efficiencyClasses, wakeJitterP95Ms, wakeSamples, highResolutionTimerAvailable,
            false, out severe);

    internal static bool TrySchedulerEvidenceShouldDeferNewPriorityTrial(
        bool ownedOrRestoredReference, DateTime capturedUtc, DateTime nowUtc, int cpuSetCount,
        int processorGroups, int efficiencyClasses, double wakeJitterP95Ms, int wakeSamples,
        bool highResolutionTimerAvailable, out bool shouldDefer) =>
        TrySchedulerEvidence(
            SchedulerDeferNewPriorityTrial, capturedUtc, nowUtc, cpuSetCount,
            processorGroups, efficiencyClasses, wakeJitterP95Ms, wakeSamples,
            highResolutionTimerAvailable, ownedOrRestoredReference, out shouldDefer);

    internal static bool TrySchedulerEvidencePercentile95Sorted(
        IReadOnlyList<double> sorted, out double percentile)
    {
        percentile = double.NaN;
        if (!AiSchedulerEvidenceAvailable || sorted.Count > 65_536)
            return false;
        double[] values;
        if (sorted is double[] array)
        {
            values = array;
        }
        else
        {
            values = new double[sorted.Count];
            for (int i = 0; i < values.Length; i++)
                values[i] = sorted[i];
        }
        try
        {
            int result = spanky_ai_scheduler_percentile95(values, (uint)values.Length, out percentile);
            return result == 1;
        }
        catch (EntryPointNotFoundException)
        {
            _aiSchedulerEvidenceAbi = 0;
            return false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }
}
