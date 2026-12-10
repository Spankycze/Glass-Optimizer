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

    private async Task<bool> ShowStyledContentAsyncPhase(string title, string subtitle, UIElement content, string primaryText, string secondaryText = "Zrušit")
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

