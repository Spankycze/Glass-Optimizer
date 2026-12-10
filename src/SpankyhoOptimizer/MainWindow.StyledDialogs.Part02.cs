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


// Progress overlay shared by long-running optimizer actions.

public sealed partial class MainWindow

{

    private bool? _lastProgressVerifiedForSmoke;

    private readonly SemaphoreSlim _progressOperationGate = new(1, 1);

    private readonly object _progressOperationSync = new();

    private CancellationTokenSource? _activeProgressCts;

    private Action? _activeProgressClose;


}


public sealed partial class MainWindow

{

    private async Task<bool> ShowStyledContentAsync(string title, string subtitle, UIElement content, string primaryText, string secondaryText = "Zrušit")

    {

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var overlay = CreateDialogOverlay();

        var card = CreateDialogCard(760, 720, 860);

        var root = CreateDialogLayout();

        root.Children.Add(CreateDialogHeader(title, subtitle));

        var scroll = DialogScroll(content); Grid.SetRow(scroll, 1); root.Children.Add(scroll);

        bool closeOnly = string.Equals(primaryText, "Zavřít", StringComparison.OrdinalIgnoreCase)

            || string.Equals(primaryText, "OK", StringComparison.OrdinalIgnoreCase);

        Task Finish(bool value) { UnmountDialog(overlay); tcs.TrySetResult(value); return Task.CompletedTask; }

        var actions = DialogActions();

        if (!closeOnly)

            actions.Children.Add(StyledDialogButton(secondaryText, false, () => Finish(false)));

        var primary = StyledDialogButton(

            string.IsNullOrWhiteSpace(primaryText) ? "Zavřít" : primaryText,

            true,

            () => Finish(true));

        actions.Children.Add(primary);

        Grid.SetRow(actions, 2);

        root.Children.Add(actions);

        card.Child = root;

        MountDialog(overlay, card, () => { UnmountDialog(overlay); tcs.TrySetResult(closeOnly); });

        return await tcs.Task;

    }

}


public sealed partial class MainWindow

{

    internal async Task RunTweakConfirmationPreviewAsync()

    {

        await ShowTweakApplyConfirmationAsync(new[]

        {

            new TweakDefinition

            {

                Id = "preview.noop", Section = "system", Group = "Náhled",

                Name = "Vypnout Game DVR — pouze náhled", Description = "Žádná změna se neprovede."

            }

        });

    }


    private async Task<bool> ShowTweakApplyConfirmationAsync(IReadOnlyList<TweakDefinition> dirty)

    {

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var overlay = CreateDialogOverlay(alpha: 78);

        var card = CreateDialogCard(560, 620, 640);

        var root = CreateDialogLayout();


        root.Children.Add(CreateDialogHeader("Potvrdit změny", $"Vybráno změn: {dirty.Count}"));


        var rows = new StackPanel();

        int index = 0;

        foreach (var tweak in dirty.Take(40))

        {

            index++;

            var row = new Grid { ColumnSpacing = 16, Padding = new Thickness(0, 10, 0, 10) };

            row.ColumnDefinitions.Add(new ColumnDefinition());

            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var label = new TextBlock { Text = tweak.Name, FontSize = 13.3, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

            row.Children.Add(label);

            var state = new TextBlock

            {

                Text = tweak.Pending ? "ZAP" : "VYP", FontSize = 12,

                Foreground = DialogSecondaryTextBrush(), VerticalAlignment = VerticalAlignment.Center

            };

            Grid.SetColumn(state, 1); row.Children.Add(state);

            rows.Children.Add(row);

            if (index < Math.Min(40, dirty.Count)) rows.Children.Add(new Border { Height = 1, Background = DialogNeutralBorderBrush(), Opacity = .45 });

        }

        if (dirty.Count > 40)

            rows.Children.Add(new TextBlock { Text = $"…a dalších {dirty.Count - 40}", Margin = new Thickness(0, 10, 0, 0), FontSize = 12.2, Foreground = DialogSecondaryTextBrush() });


        var bodyStack = new StackPanel { Spacing = 12 };

        bodyStack.Children.Add(rows);

        bodyStack.Children.Add(new TextBlock

        {

            Text = "Po aplikaci se stav ověří. Neúspěšné změny se zobrazí zvlášť.",

            FontSize = 12, Foreground = DialogSecondaryTextBrush(), TextWrapping = TextWrapping.Wrap

        });

        if (dirty.Any(x => x.Risk == TweakRisk.Advanced))

            bodyStack.Children.Add(new TextBlock { Text = "Některé změny jsou pokročilé a mohou ovlivnit zabezpečení nebo funkčnost Windows.", FontSize = 11.2, Foreground = WarningBrush(), TextWrapping = TextWrapping.Wrap });


        var scroll = DialogScroll(bodyStack); Grid.SetRow(scroll, 1); root.Children.Add(scroll);


        bool finished = false;

        void Finish(bool value, string source)

        {

            if (finished) return;

            finished = true;

            LogService.Info("dialog", $"TWEAK_APPLY_CONFIRM_FINISH source={source} accepted={value} count={dirty.Count}");

            UnmountDialog(overlay);

            tcs.TrySetResult(value);

        }


        var actions = DialogActions();

        actions.Margin = new Thickness(0);

        var cancel = StyledDialogButton("Zrušit", false, () => { Finish(false, "cancel"); return Task.CompletedTask; });

        actions.Children.Add(cancel);

        var primary = StyledDialogButton("Použít změny", true, () => { Finish(true, "apply"); return Task.CompletedTask; });

        actions.Children.Add(primary);


        Grid.SetRow(actions, 2); root.Children.Add(actions);

        card.Child = root;

        MountDialog(overlay, card, () => Finish(false, "close"));

        primary.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () => primary.Focus(FocusState.Programmatic));

        return await tcs.Task;

    }


    private async Task<int> ShowStyledChoiceAsync(string title, string message, string primaryText, string secondaryText, string closeText = "Zrušit", string? subtitle = null)

    {

        var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        var overlay = CreateDialogOverlay();

        var card = CreateDialogCard(610, 700);

        var root = CreateDialogLayout();

        root.Children.Add(CreateDialogHeader(title, subtitle));

        var body = new TextBlock { Text = message, FontSize = 13, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap, LineHeight = 20 };

        var scroll = DialogScroll(body); Grid.SetRow(scroll, 1); root.Children.Add(scroll);

        Task Finish(int value) { UnmountDialog(overlay); tcs.TrySetResult(value); return Task.CompletedTask; }

        var actions = DialogActions();

        // The top-right X/Escape already owns the neutral close path.

        // Never render a third footer close/cancel action: it looked like a random

        // "Zavřít" button in choice popups and duplicated the window chrome.

        actions.Children.Add(StyledDialogButton(secondaryText, false, () => Finish(2)));

        var primary = StyledDialogButton(primaryText, true, () => Finish(1));

        actions.Children.Add(primary);

        Grid.SetRow(actions, 2); root.Children.Add(actions);

        card.Child = root;

        MountDialog(overlay, card, () => { UnmountDialog(overlay); tcs.TrySetResult(0); });

        primary.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal,

            () => primary.Focus(FocusState.Programmatic));

        return await tcs.Task;

    }

}


public sealed partial class MainWindow

{


    // Both progress dialogs close through the same idempotent gate: the first

    // close cancels the running work, unmounts the overlay and completes once.

    private sealed class DialogCloseGate(

        Grid overlay, CancellationTokenSource cts,

        TaskCompletionSource<bool> tcs, Action<Grid> unmount, Func<bool> finished)

    {

        private bool _closed;


        internal bool Closed => _closed;


        internal void Close()

        {

            if (_closed) return;

            _closed = true;

            if (!finished()) cts.Cancel();

            unmount(overlay);

            tcs.TrySetResult(true);

        }

    }


}

