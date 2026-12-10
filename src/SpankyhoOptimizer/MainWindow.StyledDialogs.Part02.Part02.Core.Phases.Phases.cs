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

    private (Border Card, StackPanel Stack, TextBlock State, Border[] Bars, TextBlock StatusText, Grid Activity) RunCancellableProgressCardPhase(
        CancellableProgressState progressState, CancellationTokenSource cts,
        string title, string status,
        Action<Action<string>>? liveStatusBinder)
    {
        lock (_progressOperationSync) _activeProgressCts = cts;

        progressState.Overlay = CreateDialogOverlay(11000, 96);

        var card = CreateDialogCard(520, 680, z: 36);

        var stack = new StackPanel { Spacing = 14 };

        var state = new TextBlock { Text = "APLIKUJI", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = ProgressBrush() };

        var statusText = new TextBlock { Text = status, FontSize = 13.6, Foreground = DialogSecondaryTextBrush(), TextWrapping = TextWrapping.Wrap, LineHeight = 20 };

        liveStatusBinder?.Invoke(message =>

        {

            if (string.IsNullOrWhiteSpace(message)) return;

            DispatcherQueue.TryEnqueue(() =>

            {

                if (!progressState.PopupClosed && !string.Equals(statusText.Text, message, StringComparison.Ordinal))

                    statusText.Text = message;

            });

        });

        stack.Children.Add(CreateDialogHeader(title));

        stack.Children.Add(state);

        stack.Children.Add(statusText);

        var activity = new Grid { ColumnSpacing = 6, Height = 6 };

        var bars = new Border[4];

        for (int i = 0; i < bars.Length; i++)

        {

            activity.ColumnDefinitions.Add(new ColumnDefinition());

            bars[i] = new Border { CornerRadius = new CornerRadius(3), Background = _darkTheme ? GlassTrackBrush() : SurfaceAltBrush() };

            Grid.SetColumn(bars[i], i);

            activity.Children.Add(bars[i]);

        }
        return (card, stack, state, bars, statusText, activity);
    }

    private (TextBlock State, Border[] Bars, TextBlock StatusText) RunCancellableProgressTimerPhase(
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

