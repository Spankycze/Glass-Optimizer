using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task LoadDriverSummaryAsyncPhase(TextBlock target, CancellationToken token)
    {
        int generation = _navigationGeneration;
        string text;
        Exception? error = null;
        try
        {
            text = await WindowsActions.GetRealtekSummaryAsync(token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            error = ex;
            text = "Realtek kontrolu se nepodařilo načíst: " + ex.Message;
        }

        if (token.IsCancellationRequested ||
            generation != _navigationGeneration ||
            _section != "network" ||
            !ReferenceEquals(_networkRealtekSummary, target)) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "network" ||
                !ReferenceEquals(_networkRealtekSummary, target)) return;
            target.Text = text;
            target.Foreground = error == null ? TextSecondaryBrush() : WarningBrush();
            if (error != null)
                ShowActionFeedback("Realtek driver", ActionFeedbackKind.Failed, error.Message);
        });
    }
}

