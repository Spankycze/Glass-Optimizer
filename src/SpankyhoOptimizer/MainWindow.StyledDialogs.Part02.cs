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

        return await ShowStyledContentAsyncPhase(title, subtitle, content, primaryText, secondaryText);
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

