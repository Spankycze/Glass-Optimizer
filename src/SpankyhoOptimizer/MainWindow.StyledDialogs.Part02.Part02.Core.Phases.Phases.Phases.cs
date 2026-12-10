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

    private (TextBlock State, Border[] Bars, TextBlock StatusText) RunCancellableProgressTimerPhasePhase(
        CancellableProgressState progressState, CancellationTokenSource cts, Border card, StackPanel stack, TextBlock state, Border[] bars, TextBlock statusText, Grid activity)
    {
        stack.Children.Add(activity);

        int activityIndex = 0;

        int previousActivityIndex = -1;

        Brush activityIdleBrush = _darkTheme ? GlassTrackBrush() : SurfaceAltBrush();

        Brush activityActiveBrush = ProgressBrush();

        progressState.Timer = new Microsoft.UI.Xaml.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(360) };

        progressState.ActivityTick = (_, _) =>

        {

            if (previousActivityIndex >= 0) bars[previousActivityIndex].Background = activityIdleBrush;

            bars[activityIndex].Background = activityActiveBrush;

            previousActivityIndex = activityIndex;

            activityIndex = (activityIndex + 1) % bars.Length;

        };

        progressState.Timer.Tick += progressState.ActivityTick;


        void ClosePopup()

        {

            if (progressState.PopupClosed) return;

            progressState.PopupClosed = true;

            progressState.Timer.Stop();

            if (progressState.ActivityTick != null)

                progressState.Timer.Tick -= progressState.ActivityTick;

            try { cts.Cancel(); }

            finally { UnmountDialog(progressState.Overlay); }

        }


        lock (_progressOperationSync)

        {

            if (ReferenceEquals(_activeProgressCts, cts))

                _activeProgressClose = ClosePopup;

        }


        card.Child = stack;

        MountDialog(progressState.Overlay, card, ClosePopup);

        progressState.Timer.Start();
        return (state, bars, statusText);
    }
}

