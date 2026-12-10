using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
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
    private void RunDialogKeyboardContractSmoke()
    {
        var overlay = CreateDialogOverlay(12795);
        var card = CreateDialogCard(520, 460, z: 36);
        var actions = DialogActions();
        var secondary = StyledDialogButton("Zrušit", false, () => Task.CompletedTask);
        var primary = StyledDialogButton("Použít", true, () => Task.CompletedTask);
        actions.Children.Add(secondary);
        actions.Children.Add(primary);
        card.Child = actions;

        var close = MountDialog(overlay, card, () => UnmountDialog(overlay));
        if (close == null) throw new InvalidOperationException("Dialog close button missing.");
        if (!close.IsTabStop || !primary.IsTabStop || !secondary.IsTabStop)
            throw new InvalidOperationException("Dialog action is not reachable by Tab.");
        if (string.IsNullOrWhiteSpace(Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(close)) ||
            string.IsNullOrWhiteSpace(Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(primary)) ||
            string.IsNullOrWhiteSpace(Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(secondary)))
            throw new InvalidOperationException("Dialog action has no AutomationName.");

        bool hasEscape = overlay.KeyboardAccelerators.Any(x => x.Key == Windows.System.VirtualKey.Escape);
        bool hasEnter = overlay.KeyboardAccelerators.Any(x => x.Key == Windows.System.VirtualKey.Enter);
        if (!hasEscape || hasEnter)
            throw new InvalidOperationException($"Dialog accelerator contract mismatch: escape={hasEscape} globalEnter={hasEnter}.");

        if (overlay.Children.FirstOrDefault() is not Grid host ||
            host.TabFocusNavigation != Microsoft.UI.Xaml.Input.KeyboardNavigationMode.Cycle)
            throw new InvalidOperationException("Dialog host does not cycle Tab focus.");

        FrameworkElement[] tabOrder = { secondary, primary, close };
        foreach (FrameworkElement target in tabOrder)
        {
            if (!target.Focus(FocusState.Programmatic))
                throw new InvalidOperationException($"Dialog focus transition failed for {target.GetType().Name}.");
            object? focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot);
            if (!ReferenceEquals(focused, target))
                throw new InvalidOperationException("Dialog focus transition did not land on the requested control.");
            if (focused is not DependencyObject dep || !IsDescendantOf(dep, host))
                throw new InvalidOperationException("Dialog focus transition escaped the focus trap.");
        }

        if (!secondary.Focus(FocusState.Programmatic))
            throw new InvalidOperationException("Dialog focus cycle did not return to the first action.");

        UnmountDialog(overlay);
    }

    private static bool IsDescendantOf(DependencyObject child, DependencyObject ancestor)
    {
        DependencyObject? current = child;
        while (current != null)
        {
            if (ReferenceEquals(current, ancestor)) return true;
            current = VisualTreeHelper.GetParent(current);
        }
        return false;
    }

    private async Task WaitForPageScrollPolicyStableAsync(int timeoutMs = 1200)
    {
        int stable = 0;
        double lastHeight = -1;
        int steps = Math.Max(1, timeoutMs / 25);

        for (int i = 0; i < steps; i++)
        {
            double viewport = _pageScroll.ViewportHeight;
            double height = PageHost.ActualHeight;
            bool overflow = viewport > 0 && height > viewport + 1.0;
            ScrollMode expected = overflow ? ScrollMode.Enabled : ScrollMode.Disabled;
            bool heightStable = lastHeight >= 0 && Math.Abs(height - lastHeight) < 0.5;
            bool policyMatches = _pageScroll.VerticalScrollMode == expected;

            if (heightStable && policyMatches)
            {
                stable++;
                if (stable >= 3)
                    return;
            }
            else
            {
                stable = 0;
            }

            lastHeight = height;
            await Task.Delay(25);
        }

        throw new InvalidOperationException(
            $"Page scroll policy did not stabilize viewport={_pageScroll.ViewportHeight:0.##} height={PageHost.ActualHeight:0.##} mode={_pageScroll.VerticalScrollMode}");
    }

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out SidebarNativePoint point);


}
