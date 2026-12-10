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

        var (tcs, overlay, card, root) = ShowTweakConfirmationRowsPhase(dirty);
        return await ShowTweakConfirmationActionsPhaseAsync(tcs, overlay, card, root, dirty);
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
