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

    private async Task<int> RunPowerProfileBodyAsync(PowerProfilePopupState state, IProgress<PerformanceProfilesService.PowerProfileProgress> progress, bool autoClose)
    {
        try

        {

            LogService.Info("POWER_PROGRESS_POPUP_START");

            string result = await PerformanceProfilesService.ApplyPerformancePowerProfileAsync(progress, state.Cts.Token);

            if (state.CloseGate.Closed || state.Cts.IsCancellationRequested)

            {

                state.ExitCode = -2;

                return state.ExitCode;

            }

            PowerPlanStateService.InvalidateCache();

            var snap = await PowerPlanStateService.ReadAsync(forceRefresh: true);

            if (state.CloseGate.Closed || state.Cts.IsCancellationRequested)

            {

                state.ExitCode = -2;

                return state.ExitCode;

            }

            var critical = EvaluateCriticalPowerState(snap);

            int total = critical.Total;

            int active = Math.Max(0, total - critical.Drift);

            state.ExitCode = critical.ActiveOk && critical.Drift == 0 && total > 0 ? 0 : 2;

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

        catch (OperationCanceledException) when (state.Cts.IsCancellationRequested)

        {

            state.ExitCode = -2;

            LogService.Info("power", "Power Recommended popup cancelled by user.");

        }

        catch (Exception ex)

        {

            state.ExitCode = -1;

            if (!state.CloseGate.Closed)

            {

                state.Current.Text = "Chyba při aplikaci Recommended profilu";

                state.Detail.Text = ex.Message;

                state.Lines.Enqueue("✕ " + ex.Message);

                state.LogText.Text = string.Join(Environment.NewLine, state.Lines);

            }

            LogService.Error("Power progress popup failed", ex);

        }

        state.Finished = true;



        // A fully verified Recommended profile is a completed transient operation.

        // Keep the success state visible briefly, then close automatically.

        // Failures stay open so the user can inspect the read-back/log.

        if (autoClose || state.ExitCode == 0)

        {

            if (!autoClose) await Task.Delay(700);

            state.Overlay.Visibility = Visibility.Collapsed;

            await Task.Delay(100);

            try { UnmountDialog(state.Overlay); } catch { }

            return state.ExitCode;

        }



        await state.Tcs.Task;

        return state.ExitCode;
    }
}

