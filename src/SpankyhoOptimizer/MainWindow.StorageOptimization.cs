using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private Border? _storageOptimizationAdvisorCard;
    private Action? _storageOptimizationAdvisorRefresh;

    private void ScheduleStorageOptimizationAdvisor(CancellationToken token)
    {
        // The advisor is part of the cached Storage page. Reattach its real
        // card rather than recreating its controls and subscriptions.
        if (_storageOptimizationAdvisorCard is { } cached)
        {
            if (!ContentStack.Children.Contains(cached)) AttachCachedElement(cached);
            // Returning to an already-expanded card does not raise Expanding.
            // Resume any read canceled by navigation, or refresh stale results.
            if (cached.Child is Expander { IsExpanded: true })
                _storageOptimizationAdvisorRefresh?.Invoke();
            return;
        }
        int generation = _navigationGeneration;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "storage") return;
            BuildStorageOptimizationAdvisor(generation, token);
        });
    }

    private void BuildStorageOptimizationAdvisor(int generation, CancellationToken token)
    {
        var host = new StackPanel { Spacing = 8 };
        host.Children.Add(new TextBlock
        {
            Text = "Rozbal pro kontrolu skutečného stavu TRIM, NTFS a údržby SSD.",
            Foreground = TextSecondaryBrush()
        });
        Border card = BuildDashboardExpander(
            "Storage Recommended",
            "TRIM • NTFS Last Access • Scheduled Optimize • kompatibilní hodnoty",
            host);
        _storageOptimizationAdvisorCard = card;
        ContentStack.Children.Add(card);
        // Deferred cards may be created after the navigation cache snapshot.
        if (_storagePageCache != null && !_storagePageCache.Contains(card))
            _storagePageCache.Add(card);

        if (card.Child is not Expander expander) return;
        bool loading = false;
        DateTime loadedUtc = default;
        int loadingGeneration = -1;
        void RefreshOnDemand()
        {
            int currentGeneration = _navigationGeneration;
            CancellationToken currentToken = _loadCts?.Token ?? _windowLifetimeCts.Token;
            if (_section != "storage" || currentToken.IsCancellationRequested) return;
            if (loading && loadingGeneration == currentGeneration) return;
            if (DateTime.UtcNow - loadedUtc < TimeSpan.FromSeconds(30)) return;
            loading = true;
            loadingGeneration = currentGeneration;
            host.Children.Clear();
            host.Children.Add(new TextBlock
            {
                Text = "Kontroluji TRIM, NTFS a plán údržby SSD…",
                Foreground = TextSecondaryBrush()
            });
            SafeTaskService.Forget(
                LoadStorageOptimizationAdvisorAsync(host, card, expander, currentGeneration,
                    currentToken,
                    () => loadedUtc = DateTime.UtcNow,
                    () => { if (loadingGeneration == currentGeneration) loading = false; }),
                "storage", "On-demand Storage recommended readback");
        }
        _storageOptimizationAdvisorRefresh = RefreshOnDemand;
        expander.Expanding += (_, _) => RefreshOnDemand();
    }

    private async Task LoadStorageOptimizationAdvisorAsync(
        StackPanel host, Border card, Expander expander, int generation,
        CancellationToken token, Action markLoaded, Action markCompleted)
    {
        try
        {
            // All OS reads stay async. The continuation returns to WinUI only
            // to update a still-expanded card from the current navigation.
            var state = await StorageOptimizationService.ReadAsync(token);
            AiStorageGuardianStatus? guardian = await Task.Run(
                AiStorageGuardianService.ReadLatest, token);
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "storage" || !expander.IsExpanded ||
                !ReferenceEquals(_storageOptimizationAdvisorCard, card)) return;
            host.Children.Clear();
            RenderStorageOptimizationAdvisor(host, state, guardian);
            markLoaded();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            LogService.Error("storage", "Storage optimization advisor failed", ex);
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "storage" || !expander.IsExpanded ||
                !ReferenceEquals(_storageOptimizationAdvisorCard, card)) return;
            host.Children.Clear();
            host.Children.Add(new TextBlock
            {
                Text = "Aktuální stav úložiště není dostupný: " + ex.Message,
                Foreground = WarningBrush(),
                TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap
            });
        }
        finally { markCompleted(); }
    }


}
