using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task<(bool Handled, PerformanceProfilesService.NicWorkflowLease? Workflow, string OriginalValue, bool Original)> NicAbTestFlowPhaseAsync(
        NicAdvancedCardState state, NicAbMutationGuard mutation, string originalValue, bool original)
    {
        PerformanceProfilesService.NicWorkflowLease? workflow = null;
        if (!await ShowStyledConfirmAsync(
            "NIC A/B test",
            $"{state.Title}\n\nOptimizer změří baseline, přepne pouze tuto vlastnost, restartuje síťový adaptér a změří latency/jitter/loss znovu. Pokud výsledek nebude lepší, původní hodnota se automaticky obnoví.",
            "Spustit test", "Zrušit", "Síť může na několik sekund vypadnout.")) return (true, null, originalValue, original);

        // Own the NIC gate across baseline, trial and recovery, not only
        // individual writes. Another card/profile must not skew the test.
        workflow = await PerformanceProfilesService.BeginNicWorkflowAsync();
        // Capture the exact, fresh driver value after confirmation: an ON
        // boolean loses Rx-only/Tx-only Flow Control modes during restore.
        PerformanceProfilesService.InvalidateNicCache();
        var baselineCaps = await PerformanceProfilesService.GetNicCapabilitiesAsync();
        originalValue = ReadNicCapabilityForAdapter(baselineCaps, state.Title, state.CardAdapterName);
        original = NicCapabilityIsOn(originalValue)
            ?? throw new InvalidOperationException($"{state.Title}: původní stav ovladače nelze ověřit ({originalValue}).");
        state.Current = originalValue;
        NicSetToggleState(state, original);
        state.Detail.Text = "A/B: měřím baseline…";
        NetworkDiagnosticsService.Invalidate();
        var baseline = await NetworkDiagnosticsService.MeasureAsync(samples: 10);

        if (baseline.Received == 0)
            throw new InvalidOperationException("ICMP baseline nemá odpovědi; A/B test nelze spolehlivě vyhodnotit.");

        bool trialValue = !original;
        state.Detail.Text = $"A/B: přepínám na {(trialValue ? "ON" : "OFF")}…";
        await mutation.ApplyTrialAsync(async () =>
            { await workflow.SetToggleAsync(state.Aliases, trialValue, state.CardAdapterName); });
        PerformanceProfilesService.InvalidateNicCache();
        NetworkDiagnosticsService.Invalidate();
        await Task.Delay(800);

        state.Detail.Text = "A/B: měřím testovací variantu…";
        var trial = await NetworkDiagnosticsService.MeasureAsync(samples: 10);
        if (trial.Received == 0)
            throw new InvalidOperationException("Testovací varianta nemá ICMP odpovědi.");

        var evaluation = NicAbEvaluationPolicy.Evaluate(baseline, trial);
        double baselineScore = evaluation.BaselineScore;
        double trialScore = evaluation.TrialScore;
        bool improved = evaluation.Improved;

        if (!improved)
        {
            state.Detail.Text = "A/B: test nebyl lepší, obnovuji původní stav…";
            await mutation.RestoreAsync(async () =>
                { await workflow!.SetValueAsync(state.Aliases, originalValue, state.CardAdapterName); });
            PerformanceProfilesService.InvalidateNicCache();
        }

        NetworkDiagnosticsService.Invalidate();
        var fresh = await PerformanceProfilesService.GetNicCapabilitiesAsync();
        string freshValue = ReadNicCapabilityForAdapter(fresh, state.Title, state.CardAdapterName);
        bool actual = NicCapabilityIsOn(freshValue)
            ?? throw new InvalidOperationException($"{state.Title}: stav ovladače nelze ověřit ({freshValue}).");
        if (!improved && !string.Equals(freshValue, originalValue, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"{state.Title}: ovladač nepotvrdil původní hodnotu {originalValue} ({freshValue}).");
        mutation.ConfirmReadback(actual, expected: improved ? !original : original,
            restoredOriginal: !improved);
        state.Current = freshValue;
        NicSetToggleState(state, actual);

        string result = improved
            ? $"TEST LEPŠÍ — ponecháno {(actual ? "ON" : "OFF")}. Baseline {baseline.AvgMs:0.0} ms / jitter {baseline.JitterMs:0.0} / loss {baseline.LossPercent:0.0}% → test {trial.AvgMs:0.0} ms / jitter {trial.JitterMs:0.0} / loss {trial.LossPercent:0.0}%."
            : $"TEST HORŠÍ/STEJNÝ — vráceno na {(actual ? "ON" : "OFF")}. Baseline score {baselineScore:0.0}, test score {trialScore:0.0}.";
        state.Detail.Text = result;
        ShowActionFeedback(state.Title + " A/B", ActionFeedbackKind.Verified, result);
        LogService.Info("network", $"NIC_AB_TEST name={state.Title} original={original} keptTrial={improved} baselineScore={baselineScore:0.00} trialScore={trialScore:0.00}");
        return (false, workflow, originalValue, original);
    }
}

