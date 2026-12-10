using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    // Nonmutating UI verification: opening the Storage page itself must not
    // launch fsutil/Task Scheduler readback for a collapsed advisor.
    internal async Task RunStorageAdvisorLazySmokeAsync()
    {
        await ShowSectionAsync("storage");
        for (int i = 0; i < 120 && _storageOptimizationAdvisorCard == null; i++)
            await Task.Delay(25);
        Border card = _storageOptimizationAdvisorCard
            ?? throw new InvalidOperationException("Storage Recommended card never appeared.");
        if (card.Child is not Expander expander ||
            expander.Content is not StackPanel content ||
            expander.IsExpanded || content.Children.Count != 1)
            throw new InvalidOperationException("Collapsed Storage Recommended card performed eager rendering.");

        expander.IsExpanded = true;
        for (int i = 0; i < 240 && content.Children.Count < 5; i++)
            await Task.Delay(50);
        if (content.Children.Count < 5)
            throw new InvalidOperationException("Storage Recommended readback never rendered after expanding.");

        await ShowSectionAsync("overview");
        await ShowSectionAsync("storage");
        // The storage page can finish attaching its deferred shell after
        // ShowSectionAsync returns; wait for that legitimate UI transition.
        for (int i = 0; i < 80 &&
            (_storageOptimizationAdvisorCard == null ||
             !ContentStack.Children.Contains(_storageOptimizationAdvisorCard)); i++)
            await Task.Delay(25);
        if (_storageOptimizationAdvisorCard is not { } restored ||
            !ContentStack.Children.Contains(restored))
            throw new InvalidOperationException(
                $"Storage Recommended card missing after return: cache={_storagePageCache?.Count ?? 0} " +
                $"oldInCache={_storagePageCache?.Contains(card)} originalRef={ReferenceEquals(_storageOptimizationAdvisorCard, card)} " +
                $"contentChildren={ContentStack.Children.Count}.");
        if (_storagePageCache?.Contains(card) == true && !ReferenceEquals(restored, card))
            throw new InvalidOperationException("Storage Recommended unexpectedly rebuilt a cached card.");
        LogService.Info("storage", "STORAGE_ADVISOR_LAZY_SMOKE_OK firstRead=onExpand cachedCard=preserved");
    }

    private void RenderStorageOptimizationAdvisor(
        StackPanel host, StorageOptimizationSnapshot s, AiStorageGuardianStatus? ai)
    {
        RenderStorageAdvisorAiPhase(host, ai);
        RenderStorageAdvisorRowsPhase(host, s);
        RenderStorageAdvisorApplyPhase(host, s);
    }
}
