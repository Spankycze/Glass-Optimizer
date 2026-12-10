using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task<(bool Handled, int Code, string Result, int Active, int Total, (bool ActiveOk, int Drift, int Total) Critical)> RunPowerProfileApplyPhaseAsync(PowerProfilePopupState state, IProgress<PerformanceProfilesService.PowerProfileProgress> progress)
    {
        LogService.Info("POWER_PROGRESS_POPUP_START");

        string result = await PerformanceProfilesService.ApplyPerformancePowerProfileAsync(progress, state.Cts.Token);

        if (state.CloseGate.Closed || state.Cts.IsCancellationRequested)

        {

            state.ExitCode = -2;

            return (true, state.ExitCode, string.Empty, 0, 0, default);

        }

        PowerPlanStateService.InvalidateCache();

        var snap = await PowerPlanStateService.ReadAsync(forceRefresh: true);

        if (state.CloseGate.Closed || state.Cts.IsCancellationRequested)

        {

            state.ExitCode = -2;

            return (true, state.ExitCode, string.Empty, 0, 0, default);

        }

        var critical = EvaluateCriticalPowerState(snap);

        int total = critical.Total;

        int active = Math.Max(0, total - critical.Drift);

        state.ExitCode = critical.ActiveOk && critical.Drift == 0 && total > 0 ? 0 : 2;
        return (false, 0, result, active, total, critical);
    }

    private void RunPowerProfileVerifyPhase(PowerProfilePopupState state, string result, int active, int total, (bool ActiveOk, int Drift, int Total) critical)
    {
        double finalWidth = state.Track.ActualWidth > 0 ? state.Track.ActualWidth : 520;

        if (Math.Abs(state.Fill.Width - finalWidth) >= 0.5) state.Fill.Width = finalWidth;

        string finalSummary = $"{active} / {total} critical ověřeno • 100 %";

        string finalCurrent = state.ExitCode == 0 ? "Hotovo — Recommended profil je aktivní" : "Finální ověření není kompletní";

        string finalDetail = $"Finální ověření: {active}/{total} • aktivní plán {(critical.ActiveOk ? "OK" : "NE")} • {PerformanceProfilesService.GetCpuName()}";

        if (!string.Equals(state.Summary.Text, finalSummary, StringComparison.Ordinal)) state.Summary.Text = finalSummary;

        if (!string.Equals(state.Current.Text, finalCurrent, StringComparison.Ordinal)) state.Current.Text = finalCurrent;

        if (!string.Equals(state.Detail.Text, finalDetail, StringComparison.Ordinal)) state.Detail.Text = finalDetail;

        state.Lines.Enqueue((state.ExitCode == 0 ? "✓ " : "! ") + $"Ověření: {active}/{total} • aktivní plán {(critical.ActiveOk ? "OK" : "NE")}");

        state.LogText.Text = string.Join(Environment.NewLine, state.Lines);

        SystemInfoService.InvalidateDynamic();

        LogService.Info($"POWER_PROGRESS_POPUP_OK activeGuid={critical.ActiveOk} critical={active}/{total} | " + result.Replace(Environment.NewLine, " | "));
    }
}

