using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FeedbackNativeResult
    {
        public int Ready;
        public int Accepted;
        public int Reason;
        public int RangeReason;
        public double ImprovementPercent;
        public double ImprovementAbsolute;
        public double Candidate;
        public double Reference;
        public double MedianImprovement;
        public double Spread;
        public double Allowed;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_feedback_evaluate(
        double baseline, int candidateSamples, double candidateTotal,
        byte candidateMinPresent, double candidateMin, byte candidateMaxPresent, double candidateMax,
        out FeedbackNativeResult result);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_feedback_evaluate_aba(
        double baseline, double candidate, int referenceSamples, double referenceTotal,
        byte candidateMinPresent, double candidateMin, byte candidateMaxPresent, double candidateMax,
        byte referenceMinPresent, double referenceMin, byte referenceMaxPresent, double referenceMax,
        out FeedbackNativeResult result);

    internal static AiMaintenanceFeedbackVerdict MaintenanceFeedback(
        bool aba, double baseline, double candidate, int samples, double total,
        double? candidateMin, double? candidateMax, double? referenceMin = null, double? referenceMax = null)
    {
        try
        {
            RequireRuntimePolicy();
            FeedbackNativeResult result;
            int status = aba
                ? spanky_ai_feedback_evaluate_aba(baseline, candidate, samples, total,
                    (byte)(candidateMin.HasValue ? 1 : 0), candidateMin.GetValueOrDefault(),
                    (byte)(candidateMax.HasValue ? 1 : 0), candidateMax.GetValueOrDefault(),
                    (byte)(referenceMin.HasValue ? 1 : 0), referenceMin.GetValueOrDefault(),
                    (byte)(referenceMax.HasValue ? 1 : 0), referenceMax.GetValueOrDefault(), out result)
                : spanky_ai_feedback_evaluate(baseline, samples, total,
                    (byte)(candidateMin.HasValue ? 1 : 0), candidateMin.GetValueOrDefault(),
                    (byte)(candidateMax.HasValue ? 1 : 0), candidateMax.GetValueOrDefault(), out result);
            if (status != 0)
                return FeedbackUnavailable();
            return FeedbackVerdict(result, baseline, samples);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or
            BadImageFormatException or InvalidOperationException)
        {
            return FeedbackUnavailable();
        }
    }

    private static AiMaintenanceFeedbackVerdict FeedbackUnavailable() =>
        new(true, false, "NativeCore feedback unavailable; A/B/A evidence cannot be confirmed", 0, 0);

    private static AiMaintenanceFeedbackVerdict FeedbackVerdict(FeedbackNativeResult result, double baseline, int samples)
    {
        if (result.Ready != (result.Reason is 5 or 15 ? 0 : 1) ||
            result.Accepted != (result.Reason is 9 or 20 ? 1 : 0))
            return FeedbackUnavailable();
        string? rangeReason = result.RangeReason switch
        {
            1 => "missing sample range",
            2 => "invalid sample range",
            3 => "sample count, range and mean are inconsistent",
            4 => $"spread {result.Spread:0.00} > {result.Allowed:0.00}",
            _ => null
        };
        if (result.Reason is 8 or 18 ? rangeReason is null : result.RangeReason != 0)
            return FeedbackUnavailable();
        string? reason = result.Reason switch
        {
            1 => "Baseline background pressure is not measurable",
            2 => "Candidate sample count is invalid",
            3 => "Candidate accumulated feedback is invalid",
            4 => "Candidate partial range is inconsistent",
            5 => $"Collecting candidate feedback {samples}/{AiMaintenanceFeedbackPolicy.RequiredCandidateSamples}",
            6 => "Candidate sample count is inconsistent",
            7 => "Candidate feedback is invalid/noisy",
            8 => "Candidate feedback is noisy: " + rangeReason,
            9 => $"Measured background load improved {baseline:0.00}% -> {result.Candidate:0.00}% ({result.ImprovementPercent:0.0}%)",
            10 => $"No repeatable background-load benefit ({baseline:0.00}% -> {result.Candidate:0.00}%)",
            11 => "A/B/A inputs are not measurable",
            12 => "A/B/A reference sample count is invalid",
            13 => "Reference accumulated feedback is invalid",
            14 => "Reference partial range is inconsistent",
            15 => $"Collecting reference feedback {samples}/{AiMaintenanceFeedbackPolicy.RequiredCandidateSamples}",
            16 => "A/B/A reference sample count is inconsistent",
            17 => "Reference feedback is invalid/noisy",
            18 => "Reference feedback is noisy: " + rangeReason,
            19 => $"Reference A did not recover ({baseline:0.00}% -> {result.Reference:0.00}%)",
            20 => $"A/B/A confirmed {baseline:0.00}% -> {result.Candidate:0.00}% -> {result.Reference:0.00}% ({result.ImprovementPercent:0.0}% vs reference; median gain {result.MedianImprovement:0.00}pp)",
            21 => $"Candidate did not beat restored reference repeatably ({result.Candidate:0.00}% vs {result.Reference:0.00}%; median gap {result.MedianImprovement:0.00}pp)",
            _ => null
        };
        return reason is null ? FeedbackUnavailable() :
            new(result.Ready == 1, result.Accepted == 1, reason, result.ImprovementPercent, result.ImprovementAbsolute);
    }
}
