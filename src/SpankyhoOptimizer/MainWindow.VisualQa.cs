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
    internal async Task RunVisualLayoutSmokeAsync()
    {
        string? originalSub = _sub;
        string originalSection = _section;
        var failures = new List<string>();
        var warnings = new List<string>();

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

    private static void AuditVisualTree(DependencyObject root, string scope, List<string> failures, List<string> warnings)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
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

    private static void CollectNearbyText(DependencyObject root, List<string> labels, int maxDepth, int depth = 0)
    {
        if (root == null || depth > maxDepth || labels.Count >= 8) return;

        if (root is TextBlock tb && !string.IsNullOrWhiteSpace(tb.Text))
            labels.Add(Short(tb.Text));
        else if (root is ContentControl cc && cc.Content is string content && !string.IsNullOrWhiteSpace(content))
            labels.Add(Short(content));

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count && labels.Count < 8; i++)
            CollectNearbyText(VisualTreeHelper.GetChild(root, i), labels, maxDepth, depth + 1);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct KeyboardInputPacket
    {
        public uint Type;
        public KeyboardInputUnion Data;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Size = 32)]
    private struct KeyboardInputUnion
    {
        [System.Runtime.InteropServices.FieldOffset(0)]
        public KeyboardInput Keyboard;

        [System.Runtime.InteropServices.FieldOffset(0)]
        public MouseInput Mouse;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint inputCount, KeyboardInputPacket[] inputs, int size);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr processId);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();


}
