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

    private async Task ShowTweakApplyFailureAsyncPhase(IReadOnlyList<string> failures)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var overlay = CreateDialogOverlay(alpha: 78);
        var card = CreateDialogCard(620, 620, 700);
        var root = CreateDialogLayout();

        root.Children.Add(CreateDialogHeader("Některé změny se nepodařilo potvrdit",
            "Windows po aplikaci nevrátil očekávaný stav u některých položek.", WarningBrush()));

        var rows = new StackPanel { Spacing = 8 };
        foreach (string raw in failures.Take(8))
        {
            string friendly = raw
                .Replace(": read-back nepotvrdil změnu.", ": Windows změnu po aplikaci nepotvrdil.", StringComparison.OrdinalIgnoreCase)
                .Replace("read-back nepotvrdil změnu", "Windows změnu po aplikaci nepotvrdil", StringComparison.OrdinalIgnoreCase)
                .Replace("read-back", "ověření ve Windows", StringComparison.OrdinalIgnoreCase);

            var item = new TextBlock
            {
                Text = friendly, FontSize = 13, Foreground = WarningBrush(),
                TextWrapping = TextWrapping.Wrap, LineHeight = 20
            };
            rows.Children.Add(item);
        }
        if (failures.Count > 8)
            rows.Children.Add(new TextBlock
            {
                Text = $"…a dalších {failures.Count - 8}",
                FontSize = 12,
                Foreground = DialogSecondaryTextBrush(),
                Margin = new Thickness(4, 2, 0, 0)
            });

        var scroll = DialogScroll(rows);
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        Task Finish()
        {
            UnmountDialog(overlay);
            tcs.TrySetResult(true);
            return Task.CompletedTask;
        }

        var actions = DialogActions();
        actions.Margin = new Thickness(0);
        var primary = StyledDialogButton("Zavřít", true, Finish);
        actions.Children.Add(primary);

        Grid.SetRow(actions, 2);
        root.Children.Add(actions);

        card.Child = root;
        MountDialog(overlay, card, () => { UnmountDialog(overlay); tcs.TrySetResult(true); });
        primary.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal,
            () => primary.Focus(FocusState.Programmatic));
        await tcs.Task;
    }
}

