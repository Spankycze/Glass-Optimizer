using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void PopulateCustomTitleBarContentPhase()
    {
        if (AppTitleBar.ColumnDefinitions.Count != 0 || AppTitleBar.Children.Count != 0) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        AppTitleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        AppTitleBar.ColumnDefinitions.Add(new ColumnDefinition());
        long columnsMs = sw.ElapsedMilliseconds;

        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        long brandShellMs = sw.ElapsedMilliseconds - columnsMs;
        _titleBarLogoImage = new Image
        {
            Width = 24,
            Height = 24,
            Stretch = Stretch.Uniform,
            Source = SidebarIconSource("overview")
        };
        long logoMs = sw.ElapsedMilliseconds - columnsMs - brandShellMs;
        brand.Children.Add(_titleBarLogoImage);
        brand.Children.Add(new TextBlock
        {
            Text = "Glass Optimizer",
            FontSize = 15.5,
            FontWeight = FontWeights.SemiBold,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Segoe UI Variable Display, Segoe UI"),
            Foreground = TextPrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center
        });
        AppTitleBar.Children.Add(brand);
        ReattachTopUpdaterPillIfNeeded();
        long brandMs = sw.ElapsedMilliseconds - columnsMs - brandShellMs - logoMs;
        StartupDiagnostics.BufferInfo($"TITLEBAR_CONTENT columnsMs={columnsMs} brandShellMs={brandShellMs} logoMs={logoMs} brandMs={brandMs} totalMs={sw.ElapsedMilliseconds}");
    }
}

