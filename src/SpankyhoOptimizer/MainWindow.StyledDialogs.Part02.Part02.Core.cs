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

    private async Task<(bool Completed, T Result)> RunCancellableWithProgressCoreAsync<T>(
        string title,
        string status,
        Func<CancellationToken, Task<T>> work,
        Func<T, bool>? isSuccess,
        Func<T, string>? failureStatus,
        Action<Action<string>>? liveStatusBinder)
    {
    using var cts = new CancellationTokenSource();
    var progressState = new CancellableProgressState();
    try
    {
        var (stateText, bars, statusText) = RunCancellableProgressSetupPhase(progressState, cts, title, status, liveStatusBinder);
        return await RunCancellableProgressFlowPhaseAsync<T>(progressState, cts, stateText, bars, statusText, work, isSuccess, failureStatus);
    }
    catch (OperationCanceledException) when (cts.IsCancellationRequested)
    {
        _lastProgressVerifiedForSmoke = null;
        return (false, default!);
    }
    finally
    {
        // Setup, backend and visual cleanup failures must all release single-flight.

        progressState.PopupClosed = true;

        try

        {

            if (progressState.Timer != null)

            {

                progressState.Timer.Stop();

                if (progressState.ActivityTick != null)

                    progressState.Timer.Tick -= progressState.ActivityTick;

            }

            if (progressState.Overlay != null) UnmountDialog(progressState.Overlay);

        }

        finally

        {

            lock (_progressOperationSync)

            {

                if (ReferenceEquals(_activeProgressCts, cts))

                {

                    _activeProgressCts = null;

                    _activeProgressClose = null;

                }

            }

            _progressOperationGate.Release();

        }
    }
    }
}

