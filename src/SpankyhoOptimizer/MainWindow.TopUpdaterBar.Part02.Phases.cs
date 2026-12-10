using System;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private (Border GlassHighlight, Grid ContentGrid) BuildTopUpdaterPillContent()
    {
        BuildTopUpdaterStatusPhase();
        return BuildTopUpdaterContentPhase();
    }

    private void AttachTopUpdaterPill(Border glassHighlight, Grid contentGrid)
    {
        var layers = new Grid();
        layers.Children.Add(glassHighlight);
        layers.Children.Add(_topUpdaterHoverLayer);
        layers.Children.Add(contentGrid);

        var pill = new Border
        {
            Width = TopUpdaterPillWidth,
            Height = UseGlassChrome ? TopUpdaterPillHeightGlass : TopUpdaterPillHeightCompact,
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(1),
            BorderBrush = BuildLiquidFresnelRimBrush(
                Windows.UI.Color.FromArgb(204, 178, 255, 210),
                TopUpdaterBorderColor,
                Windows.UI.Color.FromArgb(72, 40, 148, 86)),
            Background = new ImageBrush
            {
                ImageSource = _topUpdaterMatrixBitmap,
                Stretch = Stretch.Fill
            },
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(UseGlassChrome ? 122 : 130, 0, 0, 0),
            Visibility = Visibility.Collapsed,
            Child = layers
        };

        AutomationProperties.SetAutomationId(pill, "top-updater-pill");
        AutomationProperties.SetName(pill, "Aktualizace Glass Optimizer");

        pill.PointerEntered += (_, _) =>
        {
            if (_topUpdaterHoverLayer != null && !_topUpdaterBusy)
                _topUpdaterHoverLayer.Opacity = 0.09;
        };
        pill.PointerExited += (_, _) =>
        {
            if (_topUpdaterHoverLayer != null)
                _topUpdaterHoverLayer.Opacity = 0;
        };
        pill.PointerPressed += (_, e) =>
        {
            if (_topUpdaterBusy) return;
            if (_topUpdaterHoverLayer != null)
                _topUpdaterHoverLayer.Opacity = 0.16;
            e.Handled = true;
        };
        pill.PointerReleased += (_, e) =>
        {
            if (_topUpdaterHoverLayer != null)
                _topUpdaterHoverLayer.Opacity = 0;
            if (_topUpdaterBusy || _availableAppUpdateManifest == null) return;
            e.Handled = true;
            SafeTaskService.Forget(StartTopUpdaterInstallAsync(_availableAppUpdateManifest), "update", "Top updater bar install");
        };
        pill.SizeChanged += (_, _) => ScheduleTopUpdaterPassthroughRefresh();

        Grid.SetColumn(pill, 0);
        Grid.SetColumnSpan(pill, 2);
        AppTitleBar.Children.Add(pill);
        _topUpdaterPill = pill;
    }
}

