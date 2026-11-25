using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int NicAbAbi = 0x000D5B00;
    private static int _nicAbAbi = -1;

    [StructLayout(LayoutKind.Sequential)]
    private struct NicAbEvaluationNative
    {
        internal double BaselineScore;
        internal double TrialScore;
        internal double RequiredGain;
        internal int Improved;
    }

    private static bool NicAbAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_nicAbAbi < 0)
                _nicAbAbi = Version >= NicAbAbi ? 1 : 0;
            return _nicAbAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_evaluate_nic_ab(
        double baselineAvgMs, double baselineJitterMs, double baselineLossPercent,
        double trialAvgMs, double trialJitterMs, double trialLossPercent,
        out NicAbEvaluationNative result);

    internal static bool TryEvaluateNicAb(
        double baselineAvgMs, double baselineJitterMs, double baselineLossPercent,
        double trialAvgMs, double trialJitterMs, double trialLossPercent,
        out double baselineScore, out double trialScore, out double requiredGain,
        out bool improved)
    {
        baselineScore = trialScore = requiredGain = 0;
        improved = false;
        if (!NicAbAvailable)
            return false;
        try
        {
            int result = spanky_evaluate_nic_ab(
                baselineAvgMs, baselineJitterMs, baselineLossPercent,
                trialAvgMs, trialJitterMs, trialLossPercent, out var native);
            if (result != 1)
                return false;
            baselineScore = native.BaselineScore;
            trialScore = native.TrialScore;
            requiredGain = native.RequiredGain;
            improved = native.Improved != 0;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            _nicAbAbi = 0;
            return false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }
}
