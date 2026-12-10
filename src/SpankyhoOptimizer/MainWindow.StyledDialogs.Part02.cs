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

