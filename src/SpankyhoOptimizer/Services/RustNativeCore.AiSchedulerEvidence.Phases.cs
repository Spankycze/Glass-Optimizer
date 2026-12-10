using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TrySchedulerEvidencePercentile95SortedPhase(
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

