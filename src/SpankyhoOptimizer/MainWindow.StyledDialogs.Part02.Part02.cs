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


    private async Task<(bool Completed, T Result)> RunCancellableWithProgressAsync<T>(

        string title,

        string status,

        Func<CancellationToken, Task<T>> work,

        Func<T, bool>? isSuccess = null,

        Func<T, string>? failureStatus = null,

        Action<Action<string>>? liveStatusBinder = null)

    {

        if (!await _progressOperationGate.WaitAsync(0))

        {

            LogService.Info("ui", $"PROGRESS_OPERATION_DUPLICATE_BLOCKED title={title}");

            return (false, default!);

        }


        using var cts = new CancellationTokenSource();

        Grid? overlay = null;

        Microsoft.UI.Xaml.DispatcherTimer? timer = null;

        System.EventHandler<object>? activityTick = null;

        bool popupClosed = false;

        try

        {

            lock (_progressOperationSync) _activeProgressCts = cts;

            overlay = CreateDialogOverlay(11000, 96);

            var card = CreateDialogCard(520, 680, z: 36);

            var stack = new StackPanel { Spacing = 14 };

            var state = new TextBlock { Text = "APLIKUJI", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = ProgressBrush() };

            var statusText = new TextBlock { Text = status, FontSize = 13.6, Foreground = DialogSecondaryTextBrush(), TextWrapping = TextWrapping.Wrap, LineHeight = 20 };

            liveStatusBinder?.Invoke(message =>

            {

                if (string.IsNullOrWhiteSpace(message)) return;

                DispatcherQueue.TryEnqueue(() =>

                {

                    if (!popupClosed && !string.Equals(statusText.Text, message, StringComparison.Ordinal))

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

            stack.Children.Add(activity);

            int activityIndex = 0;

            int previousActivityIndex = -1;

            Brush activityIdleBrush = _darkTheme ? GlassTrackBrush() : SurfaceAltBrush();

            Brush activityActiveBrush = ProgressBrush();

            timer = new Microsoft.UI.Xaml.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(360) };

            activityTick = (_, _) =>

            {

                if (previousActivityIndex >= 0) bars[previousActivityIndex].Background = activityIdleBrush;

                bars[activityIndex].Background = activityActiveBrush;

                previousActivityIndex = activityIndex;

                activityIndex = (activityIndex + 1) % bars.Length;

            };

            timer.Tick += activityTick;


            void ClosePopup()

            {

                if (popupClosed) return;

                popupClosed = true;

                timer.Stop();

                if (activityTick != null)

                    timer.Tick -= activityTick;

                try { cts.Cancel(); }

                finally { UnmountDialog(overlay); }

            }


            lock (_progressOperationSync)

            {

                if (ReferenceEquals(_activeProgressCts, cts))

                    _activeProgressClose = ClosePopup;

            }


            card.Child = stack;

            MountDialog(overlay, card, ClosePopup);

            timer.Start();

            T result = await work(cts.Token);

            if (popupClosed || cts.IsCancellationRequested)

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

            timer.Stop();

            await Task.Delay(verified ? 140 : 260, cts.Token);

            return (true, result);

        }

        catch (OperationCanceledException) when (cts.IsCancellationRequested)

        {

            _lastProgressVerifiedForSmoke = null;

            return (false, default!);

        }

        finally

        {

            // Setup, backend and visual cleanup failures must all release single-flight.

            popupClosed = true;

            try

            {

                if (timer != null)

                {

                    timer.Stop();

                    if (activityTick != null)

                        timer.Tick -= activityTick;

                }

                if (overlay != null) UnmountDialog(overlay);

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

