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

    private async Task RunCommunityCursorLayoutSizePhaseAsync(AppWindow appWindow, string output, SizeInt32 size)
    {
        var part1 = await RunCommunityCursorLayoutSizePart1Async(appWindow, size);
        await RunCommunityCursorLayoutSizePart2Async(part1.Popup, part1.Overlay, part1.Elements, part1.Cards, part1.CategoryHost, part1.OriginalCategoryChips, part1.Search, output, size, part1.Walk);
    }

    private async Task<(Task Popup, Grid Overlay, System.Collections.Generic.List<FrameworkElement> Elements, ScrollViewer Cards, StackPanel? CategoryHost, Button[] OriginalCategoryChips, TextBox Search, Action<DependencyObject> Walk)> RunCommunityCursorLayoutSizePart1Async(
        AppWindow appWindow, SizeInt32 size)
    {
        appWindow.Resize(size);
        await Task.Delay(150);
        Task popup = ShowCommunityCursorPopupAsync();
        await Task.Delay(250);
        RootGrid.UpdateLayout();
        var elements = new List<FrameworkElement>();
        void Walk(DependencyObject node)
        {
            if (node is FrameworkElement element) elements.Add(element);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Walk(VisualTreeHelper.GetChild(node, i));
        }
        Walk(RootGrid);
        var overlay = elements.OfType<Grid>().SingleOrDefault(e => e.Tag as string == "CommunityCursorModal");
        if (overlay == null)
            throw new InvalidOperationException("Community cursor modal does not cover RootGrid/sidebar.");
        if (overlay.Background is not SolidColorBrush scrim || scrim.Color.A < 64 || scrim.Color.A > 112 ||
            Math.Abs(overlay.ActualWidth - RootGrid.ActualWidth) > 1 || Math.Abs(overlay.ActualHeight - RootGrid.ActualHeight) > 1)
            throw new InvalidOperationException("Community cursor modal glass scrim is outside the translucent separation range.");
        var regions = new[] { "CursorHeader", "CursorSearch", "CursorCategories", "CursorCards", "CursorActions" }
            .Select(name => elements.Single(e => e.Name == name)).ToArray();
        double previousBottom = -1;
        foreach (var region in regions)
        {
            var bounds = region.TransformToVisual(RootGrid).TransformBounds(new Windows.Foundation.Rect(0, 0, region.ActualWidth, region.ActualHeight));
            if (region.ActualHeight <= 0 || bounds.Top < previousBottom - 0.5 || bounds.Bottom > RootGrid.ActualHeight + 0.5)
                throw new InvalidOperationException("Community cursor layout overlap/clipping: " + region.Name);
            previousBottom = bounds.Bottom;
        }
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

    private async Task RunCommunityCursorLayoutSizePart2Async(
        Task popup, Grid overlay, System.Collections.Generic.List<FrameworkElement> elements, ScrollViewer cards, StackPanel? categoryHost, Button[] originalCategoryChips, TextBox search, string output, SizeInt32 size, Action<DependencyObject> walk)
    {
        search.Text = "";
        await Task.Delay(50);
        RootGrid.UpdateLayout();
        // Every search edit must preserve the button controls, focus,
        // handlers and scroll position rather than recreate nine chips.
        if (categoryHost == null ||
            categoryHost.Children.Count != originalCategoryChips.Length ||
            originalCategoryChips.Where((chip, i) =>
                !ReferenceEquals(chip, categoryHost.Children[i])).Any())
            throw new InvalidOperationException(
                "Community cursor search recreated stable category controls.");

        // A real category change still selects a new category and
        // then restores All without reallocating the nine chips.
        foreach (int categoryIndex in new[] { 1, 0 })
        {
            var chipPeer = new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(
                originalCategoryChips[categoryIndex]);
            var chipInvoke = (Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)
                chipPeer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke);
            chipInvoke.Invoke();
            await Task.Delay(35);
        }
        if (categoryHost.Children.Count != originalCategoryChips.Length ||
            originalCategoryChips.Where((chip, i) =>
                !ReferenceEquals(chip, categoryHost.Children[i])).Any())
            throw new InvalidOperationException(
                "Community cursor category selection recreated stable controls.");
        RootGrid.UpdateLayout();
        // Filtering recreates previews; wait for the visible PNGs to decode before capture.
        for (int attempt = 0; attempt < 30; attempt++)
        {
            elements.Clear();
            walk(RootGrid);
            var previews = elements.OfType<Image>().Where(image =>
            {
                var b = image.TransformToVisual(cards).TransformBounds(new Windows.Foundation.Rect(0, 0, image.ActualWidth, image.ActualHeight));
                return b.Left >= 0 && b.Right <= cards.ActualWidth + 1 && b.Top < cards.ViewportHeight && b.Bottom > 0;
            }).ToArray();
            if (previews.Length >= 4 && previews.All(image => image.Source is BitmapImage bitmap && bitmap.PixelWidth > 0)) break;
            if (attempt == 29) throw new InvalidOperationException("Visible cursor preview images did not decode.");
            await Task.Delay(100);
        }
        if (!string.IsNullOrWhiteSpace(output))
        {
            Directory.CreateDirectory(output);
            await SaveVisualSnapshotAsync(Path.Combine(output, $"community-cursor-{size.Width}x{size.Height}.png"));
        }
        var close = elements.OfType<Button>().Single(e => e.Name == "CursorClose");
        var peer = new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(close);
        var invoke = (Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke);
        invoke.Invoke();
        await popup.WaitAsync(TimeSpan.FromSeconds(3));
        if (RootGrid.Children.Contains(overlay)) throw new InvalidOperationException("Community cursor close leaked overlay.");
        LogService.Info("visual-qa", $"COMMUNITY_CURSOR_LAYOUT_OK size={size.Width}x{size.Height} separation=yes overlap=no search=yes close=yes");
    }
}

