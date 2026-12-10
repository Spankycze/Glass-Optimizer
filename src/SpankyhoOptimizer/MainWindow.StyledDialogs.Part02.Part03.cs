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
    private async Task<int> RunPowerProfileProgressPopupAsync(bool autoClose = false)

    {
        using var cts = new CancellationTokenSource();
        var state = new PowerProfilePopupState
        {
            Tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
            Cts = cts
        };
        BuildPowerProfileShell(state);

        state.Finished = false;

        state.CloseGate = new DialogCloseGate(state.Overlay, state.Cts, state.Tcs, UnmountDialog, () => state.Finished);

        state.Card.Child = state.Root;

        state.TopClose = MountDialog(state.Overlay, state.Card, state.CloseGate.Close);

        state.Lines = new Queue<string>(128);

        state.LastProgressLogEntry = null;

        state.ExitCode = -1;

        var progress = CreatePowerProfileProgress(state);
        return await RunPowerProfileBodyAsync(state, progress, autoClose);
    }
}
