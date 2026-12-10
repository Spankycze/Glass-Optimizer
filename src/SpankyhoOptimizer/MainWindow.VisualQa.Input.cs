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
    internal async Task RunSectionTabTraversalSmokeAsync()
    {
        string originalSection = _section;
        string? originalSub = _sub;
        var failures = new List<string>();

        try
        {
            var targets = new (string Section, string? Sub)[]
            {
                ("overview", null),
                ("network", null),
                ("power", null),
                ("settings", null)
            };

            if (!ActivateKeyboardInputWindow())
                throw new InvalidOperationException("Section Tab smoke window could not become foreground before SendInput.");
            await Task.Delay(60);

            foreach (var target in targets)
            {
                _sub = target.Sub;
                await ShowSectionAsync(target.Section);
                await Task.Delay(80);

                var contentStops = new List<Control>();
                CollectVisibleTabStops(ContentStack, contentStops);
                if (contentStops.Count == 0)
                    continue;

                Control first = contentStops[0];
                if (!first.Focus(FocusState.Programmatic))
                {
                    failures.Add($"{target.Section}: first content control could not receive focus");
                    continue;
                }

                await Task.Delay(30);
                object? previous = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot);
                var visited = new HashSet<DependencyObject>();
                if (previous is DependencyObject initial) visited.Add(initial);

                int steps = Math.Min(Math.Max(contentStops.Count - 1, 2), 8);
                for (int i = 0; i < steps; i++)
                {
                    SendKeyboardKey(0x09);
                    await Task.Delay(65);

                    object? focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot);
                    if (focused is not Control control)
                    {
                        failures.Add($"{target.Section}: Tab landed on non-control/null at step {i + 1}");
                        break;
                    }
                    if (!control.IsEnabled || !control.IsTabStop || control.Visibility != Visibility.Visible)
                    {
                        failures.Add($"{target.Section}: Tab landed on invalid control {control.GetType().Name}");
                        break;
                    }
                    if (!IsDescendantOf(control, RootGrid))
                    {
                        failures.Add($"{target.Section}: focus escaped the window");
                        break;
                    }
                    if (ReferenceEquals(previous, focused))
                    {
                        failures.Add($"{target.Section}: focus got stuck on {control.GetType().Name}");
                        break;
                    }

                    visited.Add(control);
                    previous = focused;
                }

                if (visited.Count < Math.Min(3, Math.Max(1, contentStops.Count)))
                    failures.Add($"{target.Section}: too few unique focus targets visited={visited.Count} contentStops={contentStops.Count}");

                object? beforeBack = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot);
                SendShiftTab();
                await Task.Delay(65);
                object? afterBack = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot);
                if (afterBack is not Control backControl ||
                    !backControl.IsEnabled ||
                    !backControl.IsTabStop ||
                    !IsDescendantOf(backControl, RootGrid) ||
                    ReferenceEquals(beforeBack, afterBack))
                {
                    failures.Add($"{target.Section}: Shift+Tab traversal failed");
                }

                LogService.Info("visual-qa",
                    $"SECTION_TAB_TRAVERSAL section={target.Section} contentStops={contentStops.Count} visited={visited.Count}");
            }

            if (failures.Count > 0)
                throw new InvalidOperationException("Section Tab traversal regression: " + string.Join(" | ", failures.Take(12)));

            LogService.Info("visual-qa", "SECTION_TAB_TRAVERSAL_SMOKE_OK sections=4");
        }
        finally
        {
            _sub = originalSub;
            await ShowSectionAsync(originalSection);
        }
    }

    private static void CollectVisibleTabStops(DependencyObject root, List<Control> output)
    {
        if (root is Control control &&
            control.Visibility == Visibility.Visible &&
            control.IsEnabled &&
            control.IsTabStop &&
            control.ActualWidth > 0 &&
            control.ActualHeight > 0)
        {
            output.Add(control);
        }

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
            CollectVisibleTabStops(VisualTreeHelper.GetChild(root, i), output);
    }

    internal async Task RunKeyboardAccessibilitySmokeAsync()
    {
        string originalSection = _section;
        string? originalSub = _sub;
        var failures = new List<string>();
        try
        {
            var targets = new (string Section, string? Sub)[]
            {
                ("overview", null), ("network", null), ("storage", null), ("startup", null),
                ("gpu", null), ("power", null), ("defender", null),
                ("components", "Služby"), ("components", "Task Scheduler"), ("settings", null)
            };

            foreach (var target in targets)
            {
                _sub = target.Sub;
                await ShowSectionAsync(target.Section);
                await Task.Delay(20);
                AuditKeyboardTree(RootGrid, target.Section + (target.Sub == null ? "" : "/" + target.Sub), failures);
                if (failures.Count > 0)
                    throw new InvalidOperationException("Keyboard/accessibility regression: " + string.Join(" | ", failures.Take(12)));
            }

            RunDialogKeyboardContractSmoke();
            LogService.Info("visual-qa", $"KEYBOARD_ACCESSIBILITY_SMOKE_OK sections={targets.Length}");
        }
        finally
        {
            _sub = originalSub;
            await ShowSectionAsync(originalSection);
        }
    }

    private static void AuditKeyboardTree(DependencyObject root, string scope, List<string> failures)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is Control control && child is FrameworkElement fe &&
                fe.Visibility == Visibility.Visible && control.IsEnabled)
            {
                bool interactive = control is Button or ToggleSwitch or CheckBox or ComboBox;
                if (interactive && !control.IsTabStop)
                    failures.Add($"{scope}: not-tabstop {control.GetType().Name}");

                if (interactive)
                {
                    string name = Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(control);
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        if (control is Button button)
                        {
                            name = ExtractAccessibleText(button.Content) ?? "";
                            if (string.IsNullOrWhiteSpace(name))
                            {
                                object? tip = ToolTipService.GetToolTip(button);
                                name = tip switch { string s => s, TextBlock tb => tb.Text, _ => "" };
                            }
                        }
                        else if (control is ToggleSwitch ts && ts.Header != null) name = ts.Header.ToString() ?? "";
                        else if (control is CheckBox cb && cb.Content != null) name = ExtractAccessibleText(cb.Content) ?? cb.Content.ToString() ?? "";
                        else if (control is ComboBox combo && combo.Header != null) name = combo.Header.ToString() ?? "";
                    }
                    if (string.IsNullOrWhiteSpace(name))
                        failures.Add($"{scope}: unnamed {control.GetType().Name}");
                }
            }
            AuditKeyboardTree(child, scope, failures);
        }
    }


    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct SidebarNativePoint { public int X; public int Y; }

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr window, ref SidebarNativePoint point);


}
