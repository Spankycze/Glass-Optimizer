using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task DetectDefenderAndRefreshAsyncPhase(
        Models.TweakDefinition[] tweaks,
        int generation,
        CancellationToken token)
    {
        try
        {
            await _engine.DetectFreshAsync(tweaks, TimeSpan.FromSeconds(20), token);
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "defender") return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested ||
                    generation != _navigationGeneration ||
                    _section != "defender") return;
                RefreshCards();
                UpdateDefenderStaticStatus();
                if (_defenderPageCache != null)
                    _defenderPageRevisionStamp = CurrentTweakRevisionStamp();
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("Background Defender detect failed", ex);
            if (token.IsCancellationRequested || generation != _navigationGeneration) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested ||
                    generation != _navigationGeneration ||
                    _section != "defender") return;
                ShowActionFeedback(
                    "Defender — ověření stavu",
                    ActionFeedbackKind.Failed,
                    "Nepodařilo se načíst skutečný stav Defenderu: " + ex.Message);
            });
        }
    }
}

