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

    private async Task CheckBackgroundCardsAsyncPhase(Expander expander)
    {
        if (expander.IsExpanded || _backgroundActivityLoadedAt != default)
            throw new InvalidOperationException("Background Activity scanned while collapsed.");

        expander.IsExpanded = true;
        for (int i = 0; i < 300 && _backgroundActivityLoadedAt == default; i++)
            await Task.Delay(50);
        if (_backgroundActivityLoadedAt == default ||
            expander.Content is not StackPanel { Children.Count: > 2 } panel ||
            !ReferenceEquals(_backgroundActivityLoadedHost, panel))
            throw new InvalidOperationException("Background Activity did not render on its own host after expansion.");

        // Filtering must retain every existing card, including its live
        // preference buttons. No more whole-panel UI rebuild on each tap.
        var originalCards = panel.Children.OfType<Border>().ToArray();
        var filterButton = panel.Children.OfType<Button>()
            .FirstOrDefault(b => string.Equals(b.Content as string, "Jen běžící", StringComparison.Ordinal));
        if (filterButton == null)
            throw new InvalidOperationException("Background Activity running-only filter missing.");
        var refreshButton = panel.Children.OfType<Button>()
            .FirstOrDefault(b => string.Equals(b.Content as string,
                "Obnovit procesy", StringComparison.Ordinal));
        if (refreshButton == null)
            throw new InvalidOperationException("Background Activity refresh button missing.");
        // A manual refresh must be a no-op while the same panel already
        // has a scan in flight, preserving existing card objects and scan ID.
        var loadingHostBeforeClick = _backgroundActivityLoadingHost;
        int loadingGenerationBeforeClick = _backgroundActivityLoadingGeneration;
        object? scanBeforeClick = panel.Tag;
        try
        {
            _backgroundActivityLoadingHost = panel;
            _backgroundActivityLoadingGeneration = _navigationGeneration;
            new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(refreshButton).Invoke();
            if (!Equals(scanBeforeClick, panel.Tag) ||
                panel.Children.OfType<Border>().Where((b, i) =>
                    !ReferenceEquals(b, originalCards[i])).Any() ||
                panel.Children.OfType<Border>().Count() != originalCards.Length)
                throw new InvalidOperationException(
                    "Background Activity duplicate refresh modified live cards.");
        }
        finally
        {
            _backgroundActivityLoadingHost = loadingHostBeforeClick;
            _backgroundActivityLoadingGeneration = loadingGenerationBeforeClick;
        }
        new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(filterButton).Invoke();
        if (panel.Children.OfType<Border>().Where((b, i) =>
            !ReferenceEquals(b, originalCards[i])).Any())
            throw new InvalidOperationException("Background Activity filter rebuilt existing cards.");
        foreach (Border card in originalCards)
        {
            if (card.Tag is BackgroundActivityState state &&
                card.Visibility != (state.ProcessCount == 0 ? Visibility.Collapsed : Visibility.Visible))
                throw new InvalidOperationException("Background Activity running-only visibility mismatch.");
        }
        new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(filterButton).Invoke();
        if (originalCards.Any(card => card.Visibility != Visibility.Visible))
            throw new InvalidOperationException("Background Activity filter did not restore all cards.");
    }
}

