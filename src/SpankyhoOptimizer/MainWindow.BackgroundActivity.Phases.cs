using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task<Expander> CheckBackgroundSetupAsync()
    {
        await RunStartupRenderSmokeAsync();
        for (int i = 0; i < 100 && _backgroundActivityExpander == null; i++)
            await Task.Delay(25);
        var expander = _backgroundActivityExpander
            ?? throw new InvalidOperationException("Background Activity expander was not built.");
        // The returned task must complete AFTER the dispatcher action,
        // not after a successful TryEnqueue call. This is a read-only check.
        bool dispatcherApplied = false;
        await DispatchDeferredUiAsync(
            () => dispatcherApplied = true, _windowLifetimeCts.Token);
        if (!dispatcherApplied)
            throw new InvalidOperationException(
                "Background Activity dispatcher completion preceded UI action.");
        return expander;
    }

    private async Task CheckBackgroundCancelBeforeAsync()
    {
        // Cancellation before enqueue and after enqueue must both finish
        // promptly without running the queued callback. No native or
        // persisted user state is affected by this in-memory fixture.
        using (var canceledBefore = new CancellationTokenSource())
        {
            canceledBefore.Cancel();
            bool invoked = false;
            try
            {
                await DispatchDeferredUiAsync(
                    () => invoked = true, canceledBefore.Token);
                throw new InvalidOperationException(
                    "Background Activity accepted an already canceled UI dispatch.");
            }
            catch (OperationCanceledException) { }
            if (invoked)
                throw new InvalidOperationException(
                    "Background Activity applied a pre-canceled UI callback.");
        }
    }

    private async Task CheckBackgroundCancelQueuedAsync()
    {
        using (var canceledQueued = new CancellationTokenSource())
        {
            bool invoked = false;
            Task queued = DispatchDeferredUiAsync(
                () => invoked = true, canceledQueued.Token);
            canceledQueued.Cancel();
            try
            {
                await queued;
                throw new InvalidOperationException(
                    "Background Activity queued UI dispatch ignored cancellation.");
            }
            catch (OperationCanceledException) { }
            // Flush the canceled callback on the UI dispatcher. It must be
            // inert even if its queue entry executes after cancellation.
            await DispatchDeferredUiAsync(
                () => { }, _windowLifetimeCts.Token);
            if (invoked)
                throw new InvalidOperationException(
                    "Background Activity applied a canceled queued callback.");
        }
    }

    private async Task CheckBackgroundPreferenceAsync()
    {
        using (var preferenceProbeGate = new SemaphoreSlim(1, 1))
        using (var preferenceProbeCancel = new CancellationTokenSource())
        {
            if (!await TryEnterBackgroundPreferenceGateAsync(
                    preferenceProbeGate, CancellationToken.None) ||
                preferenceProbeGate.CurrentCount != 0)
                throw new InvalidOperationException(
                    "Background preference gate valid acquisition failed.");
            Task<bool> canceledWaiter = TryEnterBackgroundPreferenceGateAsync(
                preferenceProbeGate, preferenceProbeCancel.Token);
            preferenceProbeCancel.Cancel();
            if (await canceledWaiter || preferenceProbeGate.CurrentCount != 0)
                throw new InvalidOperationException(
                    "Background preference canceled waiter acquired a slot.");
            preferenceProbeGate.Release();
            if (preferenceProbeGate.CurrentCount != 1)
                throw new InvalidOperationException(
                    "Background preference canceled waiter corrupted gate count.");
        }
    }
}

