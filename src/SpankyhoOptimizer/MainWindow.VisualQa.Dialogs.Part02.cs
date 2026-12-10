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
    internal async Task RunKeyboardActivationSmokeAsync()
    {
        for (int i = 0; i < 80 && !_mainTabsCompleted; i++)
            await Task.Delay(25);
        if (!_mainTabsCompleted)
            throw new InvalidOperationException("Keyboard smoke started before deferred sidebar completed.");

        var state = new KeyboardActivationSmokeState();

        var overlay = new Grid
        {
            Background = ThemeColor(0, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        Canvas.SetZIndex(overlay, 19990);

        var host = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TabFocusNavigation = Microsoft.UI.Xaml.Input.KeyboardNavigationMode.Cycle
        };
        var panel = new StackPanel { Spacing = 8 };

        var quick = PrimaryQuickButton("Keyboard activation test", async () =>
        {
            state.QuickActivations++;
            await state.QuickRelease.Task;
        });
        var dialog = StyledDialogButton("Potvrdit test", true, async () =>
        {
            state.DialogActivations++;
            await state.DialogRelease.Task;
        });
        var toggle = new ToggleSwitch
        {
            Header = "Keyboard toggle test",
            IsOn = false,
            IsTabStop = true
        };
        toggle.Toggled += (_, _) => state.ToggleActivations++;

        panel.Children.Add(quick);
        panel.Children.Add(dialog);
        panel.Children.Add(toggle);
        host.Children.Add(panel);
        overlay.Children.Add(host);
        RootGrid.Children.Add(overlay);

        try
        {
            await RunKeyboardActivationChecksAsync(state, quick, dialog, toggle);
        }
        finally
        {
            RootGrid.Children.Remove(overlay);
        }

        await RunRealDialogKeyboardInputSmokeAsync();
        await RunNestedDialogFocusRestoreSmokeAsync();
        await RunDialogRestoreEdgeCasesSmokeAsync();
        await RunDialogChurnSmokeAsync();
    }

    internal async Task RunNavigationRaceSmokeAsync()
    {
        string originalSection = _section;
        string? originalSub = _sub;
        await RunNavigationRaceSmokeAsyncPhase(originalSection, originalSub);
    }

    private static string CollectVisualText(DependencyObject root)
    {
        var sb = new System.Text.StringBuilder();
        void Walk(DependencyObject node)
        {
            if (node is TextBlock tb && !string.IsNullOrWhiteSpace(tb.Text))
                sb.AppendLine(tb.Text);
            else if (node is TextBox box && !string.IsNullOrWhiteSpace(box.Text))
                sb.AppendLine(box.Text);

            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
                Walk(VisualTreeHelper.GetChild(node, i));
        }

        Walk(root);
        return sb.ToString();
    }
}