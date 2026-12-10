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

    private (TaskCompletionSource<bool> Tcs, Grid Overlay, Border Card, Grid Root) ShowTweakConfirmationRowsPhase(IReadOnlyList<TweakDefinition> dirty)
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
        return (tcs, overlay, card, root);
    }

    private async Task<bool> ShowTweakConfirmationActionsPhaseAsync(TaskCompletionSource<bool> tcs, Grid overlay, Border card, Grid root, IReadOnlyList<TweakDefinition> dirty)
    {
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
}

