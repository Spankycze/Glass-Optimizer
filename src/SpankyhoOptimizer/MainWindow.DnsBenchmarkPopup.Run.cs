using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task RunDnsBenchmarkRunAsync(DnsBenchmarkPopupState state)
    {
        var (completed, benchmarkClock, progress) = CreateDnsBenchmarkProgress(state);
        try
        {
            if (await RunDnsBenchmarkTryPhaseAsync(state, completed, benchmarkClock, progress)) return;
        }
        catch (OperationCanceledException)
        {
            if (!state.PopupClosed)
            {
                state.Status.Text = "Test DNS zrušen.";
                state.SummaryText.Text = completed.Count == 0
                    ? "Nebyl dokončen žádný resolver."
                    : $"Zpracováno {completed.Count} resolverů před zrušením.";
            }
        }
        catch (Exception ex)
        {
            LogService.Error("network", "DNS benchmark popup failed", ex);
            if (!state.PopupClosed)
            {
                state.Status.Text = "Test DNS selhal.";
                state.SummaryText.Text = ex.Message;
            }
        }
        finally
        {
            state.BenchmarkFinished = true;
            if (!state.PopupClosed)
            {
                state.CancelButton.Content = "Zavřít";
                state.CancelButton.Visibility = Visibility.Visible;
                if (state.TopClose != null) state.TopClose.Visibility = Visibility.Visible;
            }
            else
            {
                state.PopupCts.Dispose();
            }
        }
    }
}

