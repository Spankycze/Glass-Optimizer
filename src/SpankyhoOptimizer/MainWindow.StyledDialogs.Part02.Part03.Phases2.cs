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

            var (applyHandled, applyCode, result, active, total, critical) = await RunPowerProfileApplyPhaseAsync(state, progress);
            if (applyHandled) return applyCode;
            RunPowerProfileVerifyPhase(state, result, active, total, critical);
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

