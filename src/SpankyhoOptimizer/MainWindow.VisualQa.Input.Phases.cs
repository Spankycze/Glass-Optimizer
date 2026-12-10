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

    private async Task RunSectionTabTargetsPhaseAsync((string Section, string? Sub)[] targets, List<string> failures)
    {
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
    }
}

