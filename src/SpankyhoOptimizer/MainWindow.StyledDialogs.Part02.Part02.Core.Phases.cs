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

    private sealed class CancellableProgressState
    {
        internal Grid? Overlay { get; set; }
        internal Microsoft.UI.Xaml.DispatcherTimer? Timer { get; set; }
        internal System.EventHandler<object>? ActivityTick { get; set; }
        internal bool PopupClosed { get; set; }
    }

    private (TextBlock State, Border[] Bars, TextBlock StatusText) RunCancellableProgressSetupPhase(
        CancellableProgressState progressState, CancellationTokenSource cts,
        string title, string status,
        Action<Action<string>>? liveStatusBinder)
    {

        var (card, stack, state, bars, statusText, activity) = RunCancellableProgressCardPhase(progressState, cts, title, status, liveStatusBinder);
        return RunCancellableProgressTimerPhase(progressState, cts, card, stack, state, bars, statusText, activity);
    }

    private async Task<(bool Completed, T Result)> RunCancellableProgressFlowPhaseAsync<T>(
        CancellableProgressState progressState, CancellationTokenSource cts,
        TextBlock state, Border[] bars, TextBlock statusText,
        Func<CancellationToken, Task<T>> work,
        Func<T, bool>? isSuccess,
        Func<T, string>? failureStatus)
    {
        T result = await work(cts.Token);

        if (progressState.PopupClosed || cts.IsCancellationRequested)

            return (false, default!);

        bool verified = isSuccess?.Invoke(result) ?? true;

        _lastProgressVerifiedForSmoke = verified;

        string finalState = verified ? "OVĚŘENO ✓" : "CHYBA";

        if (!string.Equals(state.Text, finalState, StringComparison.Ordinal)) state.Text = finalState;

        state.Foreground = verified ? SuccessBrush() : WarningBrush();

        foreach (var bar in bars) bar.Background = verified ? SuccessBrush() : WarningBrush();

        if (!verified && failureStatus != null)

        {

            string message = failureStatus(result);

            if (!string.IsNullOrWhiteSpace(message) && !string.Equals(statusText.Text, message, StringComparison.Ordinal)) statusText.Text = message;

        }

        progressState.Timer.Stop();

        await Task.Delay(verified ? 140 : 260, cts.Token);

        return (true, result);
    }
}

