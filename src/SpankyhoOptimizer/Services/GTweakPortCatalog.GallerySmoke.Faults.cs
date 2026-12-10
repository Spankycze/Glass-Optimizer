using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunGalleryFaultCasesAsync(GallerySmokeState state)
    {
        // 15. Preserve both mutation and rollback exceptions.
        bool combined = false;
        try
        {
            await ExecuteGalleryMutationAsync(true, state.Capture,
                _ => throw new IOException("simulated delete error"),
                _ => throw new UnauthorizedAccessException("simulated restore error"),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            combined = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is UnauthorizedAccessException;
        }
        GallerySmokeCheck(combined, "compound exception");

        // 16. Mid-deletion cancellation runs rollback with uncancelled token.
        using var postDelete = new CancellationTokenSource();
        state.Failed = false;
        try
        {
            await ExecuteGalleryMutationAsync(true, state.Capture,
                _ =>
                {
                    postDelete.Cancel();
                    return Task.CompletedTask;
                }, state.Restore, postDelete.Token);
        }
        catch (OperationCanceledException) { state.Failed = true; }
        GallerySmokeCheck(state.Failed && state.Restored == 3, "cancellation rollback");

        // 17-18. Already-cancelled requests cannot touch any state.
        using var pre = new CancellationTokenSource();
        pre.Cancel();
        state.OldCaptured = state.Captured; int oldRestored = state.Restored;
        bool preOn = false, preOff = false;
        try
        {
            await ExecuteGalleryMutationAsync(true, state.Capture, state.Apply, state.Restore, pre.Token);
        }
        catch (OperationCanceledException) { preOn = true; }
        GallerySmokeCheck(preOn && state.Captured == state.OldCaptured && state.Applied == state.OldApplied &&
            state.Restored == oldRestored, "pre-cancel ON");
        try
        {
            await ExecuteGalleryMutationAsync(false, state.Capture, state.Apply, state.Restore, pre.Token);
        }
        catch (OperationCanceledException) { preOff = true; }
        GallerySmokeCheck(preOff && state.Restored == oldRestored, "pre-cancel OFF");

        // 19. Cancellation following backup prevents a deletion.
        using var cancelledAfterBackup = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteGalleryMutationAsync(true,
                _ =>
                {
                    cancelledAfterBackup.Cancel();
                    return Task.CompletedTask;
                }, state.Apply, state.Restore, cancelledAfterBackup.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        GallerySmokeCheck(cancelled && state.Applied == state.OldApplied, "backup cancellation");

        // 20. Restore both namespace views even if the first state.Restore fails.
        List<int> attempts = new();
        bool twoErrors = false;
        try
        {
            await RestoreGalleryViewsAsync((i, token) =>
            {
                GallerySmokeCheck(!token.IsCancellationRequested, "view restore cancelled");
                attempts.Add(i);
                if (i == 0)
                    throw new IOException("simulated native restore failure");
                throw new InvalidOperationException("simulated WOW receipt failure");
            });
        }
        catch (AggregateException ex) { twoErrors = ex.InnerExceptions.Count == 2; }
        GallerySmokeCheck(twoErrors && attempts.SequenceEqual(new[] { 0, 1 }),
            "independent native WOW restore");
    }
}

