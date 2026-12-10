using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task RunStorageDeferredResumeTailPhaseAsync(bool emptyReady, string emptyDetail)
    {
        await ShowSectionAsync("overview");
        await ShowSectionAsync("storage");
        bool maintenanceReattached = _storageMaintenanceCard != null &&
            ContentStack.Children.Contains(_storageMaintenanceCard);

        await ShowSectionAsync("overview");
        InvalidateStoragePageCache(includeStaticShell: true);
        var interrupted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        StackPanel? partialHost = null;
        Border? firstCard = null;
        int cardsAtCancel = 0;
        bool observing = true;
        async Task SupersedePartialAsync()
        {
            try
            {
                await ShowSectionAsync("overview");
                await ShowSectionAsync("storage");
                interrupted.TrySetResult(true);
            }
            catch (Exception ex) { interrupted.TrySetException(ex); }
        }
        void ObservePartial()
        {
            if (!observing) return;
            int count = CountClassicTweakCards(_storageTweakHost);
            if (_section == "storage" && count > 0 && count < 4)
            {
                observing = false;
                partialHost = _storageTweakHost;
                firstCard = partialHost!.Children.OfType<Border>().First(x => x.Child is Grid);
                cardsAtCancel = count;
                CaptureStoragePageCache();
                SafeTaskService.Forget(SupersedePartialAsync(), "storage", "Partial batch resume smoke");
                return;
            }
            if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ObservePartial))
                interrupted.TrySetException(new InvalidOperationException("Storage partial observer could not enqueue."));
        }
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ObservePartial);
        try
        {
            await ShowSectionAsync("storage");
            await interrupted.Task.WaitAsync(TimeSpan.FromSeconds(4));
        }
        finally { observing = false; }
        for (int i = 0; i < 80 && CountClassicTweakCards(partialHost) < 4; i++)
            await Task.Delay(25);
        await Task.Delay(100);
        bool partialReady = partialHost != null && ReferenceEquals(_storageTweakHost, partialHost) &&
            CountClassicTweakCards(partialHost) == 4 && firstCard != null &&
            partialHost.Children.Contains(firstCard) &&
            partialHost.Children.Count == _tweaks.Count + _tweaks.Select(t => t.Group).Distinct().Count();
        LogService.Info("performance",
            $"STORAGE_CONTENT_RESUME_PROBE emptyReady={emptyReady} {emptyDetail} maintenanceReattached={maintenanceReattached} partialReady={partialReady} cardsAtCancel={cardsAtCancel} partialCards={CountClassicTweakCards(partialHost)}");
        if (!emptyReady || !maintenanceReattached || !partialReady)
            throw new InvalidOperationException($"Storage deferred content did not resume: {emptyDetail}; maintenanceReattached={maintenanceReattached}; partialCards={CountClassicTweakCards(partialHost)}.");
        LogService.Info("performance", "STORAGE_CONTENT_RESUME_SMOKE_OK emptyCache=true partialCache=true controlsPreserved=true duplicates=false");
    }
}

