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
        var (overviewHero, heroHeight, bannerHeight) = UpdateRowlessShellSetupPhase(width, heroHeightOverride);
        UpdateRowlessShellHeroPhase(height, overviewHero, heroHeight, bannerHeight);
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
