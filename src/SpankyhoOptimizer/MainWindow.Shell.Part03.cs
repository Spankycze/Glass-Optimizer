using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void UpdateRowlessShellGeometry(double width = 0, double? heroHeightOverride = null, double height = 0)
    {
        double actualWidth = width > 1
            ? width
            : (RootGrid.ActualWidth > 1 ? RootGrid.ActualWidth : StartupClientWidth);
        bool overviewHero = string.Equals(_section, "overview", StringComparison.OrdinalIgnoreCase);
        double heroHeight = heroHeightOverride ?? CalculateSectionHeroHeight(_section, actualWidth);
        Visibility headerVisibility = overviewHero ? Visibility.Visible : Visibility.Collapsed;
        if (HeaderCard.Visibility != headerVisibility)
            HeaderCard.Visibility = headerVisibility;
        // Keep horizontal padding consistent through Resize, navigation,
        // and the breakpoint. Vertical Overview insets remain 8/10 so all
        // six meters retain the original scroll-free layout.
        double sidePadding = ShellViewportPaddingPolicy.IsCompact(actualWidth) ? 16d : 24d;
        var pagePadding = overviewHero
            ? new Thickness(sidePadding, 8, sidePadding, 10)
            : new Thickness(sidePadding, 24, sidePadding, 24);
        if (!PageHost.Padding.Equals(pagePadding))
            PageHost.Padding = pagePadding;
        if (_mainTabsShell != null)
        {
            if (_mainTabsShell.Width != ShellSidebarWidth)
                _mainTabsShell.Width = ShellSidebarWidth;
            var sidebarMargin = new Thickness(0, UseGlassChrome ? ShellTitleBarHeight : 38, 0, 0);
            if (!_mainTabsShell.Margin.Equals(sidebarMargin))
                _mainTabsShell.Margin = sidebarMargin;
            if (_mainTabsShell.Visibility != Visibility.Visible)
                _mainTabsShell.Visibility = Visibility.Visible;
            if (_mainTabsShell.Opacity != 1)
                _mainTabsShell.Opacity = 1;
            if (_mainTabsShell.HorizontalAlignment != HorizontalAlignment.Left)
                _mainTabsShell.HorizontalAlignment = HorizontalAlignment.Left;
            if (_mainTabsShell.VerticalAlignment != VerticalAlignment.Stretch)
                _mainTabsShell.VerticalAlignment = VerticalAlignment.Stretch;
            if (Canvas.GetZIndex(_mainTabsShell) != 40)
                Canvas.SetZIndex(_mainTabsShell, 40);
            EnsureSidebarScrollHost();
        }
        if (_actionBarInitialized)
        {
            var actionMargin = new Thickness(ShellSidebarWidth + 20,0,20,20);
            if (!ActionBar.Margin.Equals(actionMargin))
                ActionBar.Margin = actionMargin;
        }
        // Hero visually continues underneath the custom titlebar; do not reserve a separate titlebar gap.
        double bannerHeight = Math.Max(1d, heroHeight);

        if (double.IsNaN(HeaderCard.Height) || Math.Abs(HeaderCard.Height - heroHeight) > 0.1)
            HeaderCard.Height = heroHeight;
        if (HeaderCard.VerticalAlignment != VerticalAlignment.Top)
            HeaderCard.VerticalAlignment = VerticalAlignment.Top;

        var heroFrame = _heroImageFrame ?? (HeaderCard.Child as Grid)?.Children.OfType<Border>().FirstOrDefault();
        if (heroFrame != null)
        {
            _heroImageFrame = heroFrame;
            if (double.IsNaN(heroFrame.Height) || Math.Abs(heroFrame.Height - bannerHeight) > 0.1)
                heroFrame.Height = bannerHeight;

            var desiredHeroMargin = new Thickness(HeroFrameLeft, 0, HeroFrameRight, 0);
            if (!heroFrame.Margin.Equals(desiredHeroMargin))
                heroFrame.Margin = desiredHeroMargin;
            if (heroFrame.VerticalAlignment != VerticalAlignment.Top)
                heroFrame.VerticalAlignment = VerticalAlignment.Top;
        }

        double subNavHeight =
            SubNavShell != null && SubNavShell.Visibility == Visibility.Visible
                ? Math.Max(0, SubNavShell.ActualHeight)
                : 0;
        if (SubNavShell != null)
        {
            var desiredSubNavMargin = new Thickness(ShellSidebarWidth, heroHeight, 0, 0);
            if (!SubNavShell.Margin.Equals(desiredSubNavMargin))
                SubNavShell.Margin = desiredSubNavMargin;
            if (SubNavShell.VerticalAlignment != VerticalAlignment.Top)
                SubNavShell.VerticalAlignment = VerticalAlignment.Top;
        }

        double actionReserve = 0;
        if (ActionBar != null && ActionBar.Visibility == Visibility.Visible)
            actionReserve = Math.Max(0, ActionBar.ActualHeight + ActionBar.Margin.Bottom);

        if (_pageScroll != null)
        {
            double overviewLift = overviewHero ? OverviewPageLift : 0d;
            var desiredPageMargin = new Thickness(
                ShellSidebarWidth,
                Math.Max(0, heroHeight + subNavHeight - overviewLift),
                0,
                actionReserve);
            if (!_pageScroll.Margin.Equals(desiredPageMargin))
                _pageScroll.Margin = desiredPageMargin;

            // Rowless shell cannot rely on VerticalAlignment=Stretch here. On cold startup
            // WinUI can measure the ScrollViewer at 0 px high while its content is already
            // fully measured, leaving Overview built but completely invisible.
            double actualHeight = height > 1
                ? height
                : (RootGrid.ActualHeight > 1 ? RootGrid.ActualHeight : 860d);
            if (actualHeight > 1)
            {
                double availableHeight = Math.Max(1d, actualHeight - desiredPageMargin.Top - desiredPageMargin.Bottom);
                if (double.IsNaN(_pageScroll.Height) || Math.Abs(_pageScroll.Height - availableHeight) > 0.5)
                    _pageScroll.Height = availableHeight;
            }
        }
        // Navigation changes the caption extent only when switching between
        // Overview and a regular page. Don't make expensive native region calls
        // for each intermediate SizeChanged during a mouse resize.
        if (_customTitleBarPrimed &&
            (_heroDragSignature == null || _heroDragSignature.Value.Overview != overviewHero))
            UpdateHeroDragRegions();
    }

    private void OnPageHostKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (_pageScroll.VerticalScrollMode != ScrollMode.Enabled || _pageScroll.ScrollableHeight <= 1)
            return;

        DependencyObject? focused = RootGrid.XamlRoot == null
            ? null
            : Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot) as DependencyObject;

        if (IsPageScrollKeyReserved(focused))
        {
            if (e.Key is Windows.System.VirtualKey.Home
                or Windows.System.VirtualKey.End
                or Windows.System.VirtualKey.PageDown
                or Windows.System.VirtualKey.PageUp)
            {
                double preservedOffset = _pageScroll.VerticalOffset;
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (_pageScroll.VerticalScrollMode == ScrollMode.Enabled &&
                        Math.Abs(_pageScroll.VerticalOffset - preservedOffset) > 0.5)
                    {
                        _pageScroll.ChangeView(null, preservedOffset, null, true);
                    }
                });
            }
            return;
        }

        if (ApplyPageScrollKeyForPolicy(e.Key))
            e.Handled = true;
    }

    private bool ApplyPageScrollKeyForPolicy(Windows.System.VirtualKey key)
    {
        if (_pageScroll.VerticalScrollMode != ScrollMode.Enabled || _pageScroll.ScrollableHeight <= 1)
            return false;

        double target;
        switch (key)
        {
            case Windows.System.VirtualKey.Home:
                target = 0;
                break;
            case Windows.System.VirtualKey.End:
                target = _pageScroll.ScrollableHeight;
                break;
            case Windows.System.VirtualKey.PageDown:
                target = Math.Min(
                    _pageScroll.ScrollableHeight,
                    _pageScroll.VerticalOffset + Math.Max(1, _pageScroll.ViewportHeight * 0.9));
                break;
            case Windows.System.VirtualKey.PageUp:
                target = Math.Max(
                    0,
                    _pageScroll.VerticalOffset - Math.Max(1, _pageScroll.ViewportHeight * 0.9));
                break;
            default:
                return false;
        }

        _pageScroll.ChangeView(null, target, null, true);
        return true;
    }

    private bool IsPageScrollKeyReserved(DependencyObject? focused)
    {
        DependencyObject? current = focused;
        while (current != null && !ReferenceEquals(current, PageHost))
        {
            if (current is TextBox or RichEditBox or PasswordBox or ComboBox or Slider)
                return true;

            // A button/toggle hosted inside a virtualized ListView still belongs to the
            // page keyboard-scroll contract. Reserve PageUp/PageDown/Home/End only when
            // the ListView itself owns focus, not merely because it is an ancestor.
            if (current is ListViewBase && ReferenceEquals(current, focused))
                return true;

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private Border BuildHeroPlaceholder(Brush shellBackdrop)
    {
        // The current Overview hero is intentionally lightweight. Building it on the
        // first frame avoids a visible empty-header -> real-header swap with negligible
        // startup cost. Expensive image/data work remains deferred separately.
        Border hero = BuildBlackOverviewHeader();
        hero.Background = UseGlassChrome ? ThemeColor(0, 0, 0, 0) : shellBackdrop;
        hero.BorderThickness = new Thickness(0);
        _heroDeferredCompleted = true;
        return hero;
    }

    private Border BuildMainTabs(Brush shellBackdrop)
    {
        var shell = new Border
        {
            Background = shellBackdrop,
            BorderBrush = _darkTheme ? ThemeColor(0,0,0,0) : BorderThemeBrush(),
            BorderThickness = _darkTheme ? new Thickness(0) : new Thickness(0, 0, 1, 0),
            Padding = new Thickness(10, 16, 10, 16)
        };
        _mainTabsShell = shell;
        CategoryBar = new StackPanel { Spacing = 4 };
        shell.Child = new ScrollViewer
        {
            Content = CategoryBar,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            Background = ThemeColor(0, 0, 0, 0)
        };
        return shell;
    }

    private void EnsureSidebarScrollHost()
    {
        if (_mainTabsShell == null) return;
        if (_mainTabsShell.Child is ScrollViewer sv)
        {
            if (!ReferenceEquals(sv.Content, CategoryBar))
                sv.Content = CategoryBar;
            return;
        }

        _mainTabsShell.Child = new ScrollViewer
        {
            Content = CategoryBar,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            Background = ThemeColor(0, 0, 0, 0)
        };
    }
}
