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

    private static void AuditKeyboardTreePhase(DependencyObject root, string scope, List<string> failures, int count)
    {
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
}
