using System;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public enum TweakViewMode
{
    Manual,
    Diagnostics
}

public sealed record TweakPolicyInfo(
    bool CanEdit,
    string Verdict,
    string Detail);

public static class TweakPolicyService
{
    public static TweakPolicyInfo Evaluate(TweakDefinition tweak, TweakViewMode mode)
    {
        bool supported;
        bool pendingLazyCheck;
        bool revalidate;
        bool canEdit;
        string verdict;

        var nativeInput = new RustNativeCore.TweakPolicyNativeInput
        {
            ExecutionState = (int)tweak.ExecutionState,
            Risk = (int)tweak.Risk,
            ViewMode = (int)mode,
            IsLoaded = (byte)(tweak.IsLoaded ? 1 : 0),
            Recommended = (byte)(tweak.Recommended ? 1 : 0),
            LazyDetect = (byte)(tweak.LazyDetect ? 1 : 0),
            NeedsRevalidation = (byte)(tweak.IsLoaded && tweak.ExecutionState != TweakExecutionState.Unsupported &&
                WindowsBuildRevalidationService.NeedsRevalidation(tweak) ? 1 : 0),
            HasLastError = (byte)(tweak.LastError != null ? 1 : 0)
        };

        if (RustNativeCore.TryEvaluateTweakPolicy(in nativeInput, out var eval))
        {
            supported = eval.Supported != 0;
            pendingLazyCheck = eval.PendingLazyCheck != 0;
            revalidate = eval.Revalidate != 0;
            canEdit = eval.CanEdit != 0;
            verdict = eval.VerdictCode switch
            {
                RustNativeCore.TweakVerdictNeedsRevalidation => "Needs revalidation",
                RustNativeCore.TweakVerdictChecking => "Checking",
                RustNativeCore.TweakVerdictRequiresElevation => "Requires elevation",
                RustNativeCore.TweakVerdictUnsupported => "Unsupported",
                RustNativeCore.TweakVerdictRequiresRestart => "Requires restart",
                RustNativeCore.TweakVerdictNeedsAttention => "Needs attention",
                RustNativeCore.TweakVerdictRecommended => "Recommended",
                RustNativeCore.TweakVerdictAdvanced => "Advanced",
                _ => "Manual"
            };
        }
        else
        {
            supported = tweak.IsLoaded && tweak.ExecutionState != TweakExecutionState.Unsupported;
            bool safeRecommended = tweak.Recommended && tweak.Risk != TweakRisk.Advanced;
            pendingLazyCheck = tweak.LazyDetect && !tweak.IsLoaded &&
                tweak.ExecutionState != TweakExecutionState.Failed &&
                tweak.ExecutionState != TweakExecutionState.RequiresElevation;
            revalidate = supported && WindowsBuildRevalidationService.NeedsRevalidation(tweak);
            canEdit = supported && mode != TweakViewMode.Diagnostics;
            verdict = revalidate ? "Needs revalidation"
                : pendingLazyCheck ? "Checking"
                : tweak.ExecutionState == TweakExecutionState.RequiresElevation ? "Requires elevation"
                : !supported ? "Unsupported"
                : tweak.ExecutionState == TweakExecutionState.RequiresRestart ? "Requires restart"
                : tweak.LastError != null || tweak.ExecutionState == TweakExecutionState.Failed ? "Needs attention"
                : safeRecommended ? "Recommended"
                : tweak.Risk == TweakRisk.Advanced ? "Advanced"
                : "Manual";
        }

        string verified = tweak.LastVerifiedUtc is DateTime ts
            ? ts.ToLocalTime().ToString("g")
            : "nikdy";
        string detail = revalidate
            ? "Windows build se změnil; před Recommended použitím je potřeba nový read-back."
            : pendingLazyCheck
            ? "Stav se kontroluje na pozadí…"
            : !supported ? tweak.Status
            : $"Stav: {tweak.Status} ({tweak.ExecutionState}) • Ověřeno: {verified}";
        if (!string.IsNullOrWhiteSpace(tweak.LastError))
            detail += " • Chyba: " + tweak.LastError;
        if (!string.IsNullOrWhiteSpace(tweak.Warning))
            detail += " • Pozor: " + tweak.Warning;

        return new TweakPolicyInfo(canEdit, verdict, detail);
    }
}
