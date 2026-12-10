using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Windowing;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using System.Runtime.InteropServices.WindowsRuntime;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task<(Task Popup, Grid Overlay, System.Collections.Generic.List<FrameworkElement> Elements, ScrollViewer Cards, StackPanel? CategoryHost, Button[] OriginalCategoryChips, TextBox Search, Action<DependencyObject> Walk)> RunCommunityCursorLayoutSizePart1TailPhaseAsync(Task popup, Grid overlay, System.Collections.Generic.List<FrameworkElement> elements, FrameworkElement[] regions, Action<DependencyObject> Walk)
    {
        var modalElements = new List<FrameworkElement>();
        void CollectModal(DependencyObject node)
        {
            if (node is FrameworkElement element) modalElements.Add(element);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) CollectModal(VisualTreeHelper.GetChild(node, i));
        }
        CollectModal(overlay);
        if (modalElements.OfType<TextBlock>().Count(e => e.Text == "Kurzory") != 1)
            throw new InvalidOperationException("Cursor title is duplicated.");
        var cards = (ScrollViewer)regions[3];
        var categoryHost = ((ScrollViewer)regions[2]).Content as StackPanel;
        var originalCategoryChips = categoryHost?.Children.OfType<Button>().ToArray() ?? Array.Empty<Button>();
        if (originalCategoryChips.Length != CommunityCursorCategories.Length)
            throw new InvalidOperationException("Cursor category buttons were not built.");
        var initialCount = modalElements.OfType<TextBlock>().FirstOrDefault(e => e.Name == "CursorCount");
        if (initialCount == null ||
            !CursorPackCountRegex().IsMatch(initialCount.Text))
            throw new InvalidOperationException("Cursor library did not expose a non-empty pack count: " + (initialCount?.Text ?? "missing"));
        if (cards.ScrollableWidth > 1 || cards.ViewportHeight < 120)
            throw new InvalidOperationException("Community cursor list viewport is clipped.");
        var search = elements.OfType<TextBox>().Single(e => e.Name == "CursorQuery");
        search.Text = "__no_cursor_match__";
        bool filtered = false;
        for (int attempt = 0; attempt < 12; attempt++)
        {
            await Task.Delay(25);
            RootGrid.UpdateLayout();
            elements.Clear();
            Walk(RootGrid);
            if (elements.OfType<TextBlock>().Any(e => e.Name == "CursorCount" && e.Text == "0 packů kurzorů"))
            {
                filtered = true;
                break;
            }
        }
        if (!filtered)
            throw new InvalidOperationException("Community cursor search did not filter after rendering settled.");
        var resultHost = cards.Content as StackPanel;
        var emptyResult = resultHost?.Children.FirstOrDefault();
        if (emptyResult is not TextBlock)
            throw new InvalidOperationException("Community cursor empty-state card is missing.");
        search.Text = "__no_cursor_match__and_still_empty__";
        await Task.Delay(35);
        if (resultHost == null || resultHost.Children.Count != 1 ||
            !ReferenceEquals(emptyResult, resultHost.Children[0]))
            throw new InvalidOperationException(
                "Unchanged cursor search results rebuilt the empty-state XAML.");
        return (popup, overlay, elements, cards, categoryHost, originalCategoryChips, search, Walk);
    }
}

