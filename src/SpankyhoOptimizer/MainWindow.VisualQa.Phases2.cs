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

    private static void AuditVisualTreePhase(DependencyObject root, string scope, List<string> failures, List<string> warnings, int count)
    {
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement fe && fe.Visibility == Visibility.Visible)
            {
                if (double.IsNaN(fe.ActualWidth) || double.IsNaN(fe.ActualHeight) ||
                    double.IsInfinity(fe.ActualWidth) || double.IsInfinity(fe.ActualHeight) ||
                    fe.ActualWidth < 0 || fe.ActualHeight < 0)
                {
                    failures.Add($"{scope}: invalid-size {fe.GetType().Name} {fe.ActualWidth:0.##}x{fe.ActualHeight:0.##}");
                }

                if (fe is TextBlock tb && !string.IsNullOrWhiteSpace(tb.Text))
                {
                    if (tb.IsTextTrimmed && tb.TextTrimming == TextTrimming.None)
                        failures.Add($"{scope}: clipped-text '{Short(tb.Text)}'");
                }

                if (fe is Button button)
                {
                    string accessible = AutomationProperties.GetName(button);
                    bool hasTextContent = button.Content is string s && !string.IsNullOrWhiteSpace(s);
                    if (!hasTextContent && string.IsNullOrWhiteSpace(accessible))
                        warnings.Add($"{scope}: unnamed-button");
                }

                if (fe is ToggleSwitch toggle)
                {
                    string accessible = AutomationProperties.GetName(toggle);
                    bool hasHeader = toggle.Header != null && !string.IsNullOrWhiteSpace(toggle.Header.ToString());
                    if (!hasHeader && string.IsNullOrWhiteSpace(accessible))
                    {
                        DependencyObject? parent = VisualTreeHelper.GetParent(toggle);
                        string parentType = parent?.GetType().Name ?? "none";
                        string tag = toggle.Tag?.ToString() ?? "";
                        string data = toggle.DataContext?.GetType().Name ?? "";
                        string siblingText = "";
                        var ancestorTypes = new List<string>();
                        DependencyObject? cursor = parent;
                        var labels = new List<string>();
                        for (int depth = 0; cursor != null && depth < 4; depth++)
                        {
                            ancestorTypes.Add(cursor.GetType().Name);
                            CollectNearbyText(cursor, labels, 4);
                            cursor = VisualTreeHelper.GetParent(cursor);
                        }
                        siblingText = string.Join(" / ", labels.Distinct(StringComparer.OrdinalIgnoreCase).Take(4));
                        string ancestorPath = string.Join(">", ancestorTypes);
                        warnings.Add($"{scope}: unnamed-toggle parent={parentType} tag={Short(tag)} data={data} ancestors={ancestorPath} text={siblingText}");
                    }
                }
            }

            AuditVisualTree(child, scope, failures, warnings);
        }
    }
}
