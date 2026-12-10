using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private string? _lastAiProgressFinalSummary;

    private sealed class AiProgressRow
    {
        public required AiChoice Choice { get; init; }
        public required TextBlock Status { get; init; }
        public required TextBlock Time { get; init; }
    }

    private async Task RunAiModulesProgressAsync(AiChoice[] selected, bool revert, CancellationToken externalToken = default, bool dryRun = false, bool excludeOptions = false)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        var state = new AiProgressState { Selected = selected, Revert = revert, DryRun = dryRun, ExcludeOptions = excludeOptions, Cts = cts };
        BuildAiProgressShell(state);
        state.PopupClosed = false;
        var buttons = DialogActions();
        state.Buttons = buttons;
        var cancel = StyledDialogButton("Zrušit", false, () => { AiClosePopup(state); return Task.CompletedTask; });
        state.CancelButton = cancel;
        buttons.Children.Add(cancel); Grid.SetRow(buttons, 2); state.Root.Children.Add(buttons);
        state.Card.Child = state.Root;
        state.TopClose = MountDialog(state.Overlay, state.Card, () => AiClosePopup(state));
        state.Lines = new Queue<string>(256);
        state.PendingLines = new System.Collections.Concurrent.ConcurrentQueue<(string Text, bool Error)>();
        state.AppendUiQueued[0] = 0;
        state.LastScriptOutputTicks[0] = DateTime.UtcNow.Ticks;
        await RunAiProgressBodyAsync(state);
    }
}
