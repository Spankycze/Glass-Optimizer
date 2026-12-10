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

    internal async Task RunVisualLayoutSmokeAsyncPhase(string? originalSub, string originalSection, System.Collections.Generic.List<string> failures, System.Collections.Generic.List<string> warnings)
    {
        try
        {
            var targets = new (string Section, string? Sub)[]
            {
                ("overview", null),
                ("system", null),
                ("network", null),
                ("storage", null),
                ("startup", null),
                ("gpu", null),
                ("power", null),
                ("defender", null),
                ("components", "Služby"),
                ("components", "Task Scheduler"),
                ("debloat", null),
                ("fixer", null),
                ("settings", null)
            };

            foreach (var target in targets)
            {
                _sub = target.Sub;
                await ShowSectionAsync(target.Section);
                await Task.Delay(25);

                AuditVisualTree(RootGrid, target.Section + (target.Sub == null ? "" : "/" + target.Sub), failures, warnings);
                if (failures.Count > 0)
                    throw new InvalidOperationException("Visual layout regression: " + string.Join(" | ", failures.Take(12)));
                if (target.Section == "debloat")
                {
                    var boxes = new List<CheckBox>();
                    void CollectRemoveBoxes(DependencyObject node)
                    {
                        if (node is CheckBox box && box.Visibility == Visibility.Visible) boxes.Add(box);
                        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                            CollectRemoveBoxes(VisualTreeHelper.GetChild(node, i));
                    }
                    for (int attempt = 0; attempt < 20; attempt++)
                    {
                        boxes.Clear();
                        CollectRemoveBoxes(RootGrid);
                        if (boxes.Count > 0 && boxes.Any(box => box.IsChecked == true)) break;
                        await Task.Delay(50);
                    }
                    if (boxes.Count == 0 || !boxes.Any(box => box.IsChecked == true))
                        throw new InvalidOperationException("Debloater remove checkboxes did not bind to selected rows.");
                }
            }

            foreach (string warning in warnings.Take(30))
                LogService.Info("visual-qa", "VISUAL_QA_WARN " + warning);

            LogService.Info("visual-qa",
                $"VISUAL_LAYOUT_SMOKE_OK sections={targets.Length} warnings={warnings.Count}");
        }
        finally
        {
            _sub = originalSub;
            await ShowSectionAsync(originalSection);
        }
    }
}
