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
    private void EnsureTopUpdaterPillAttached()
    {
        if (AppTitleBar == null || AppTitleBar.ColumnDefinitions.Count < 2)
            return;

        if (_topUpdaterPill != null && ReferenceEquals(_topUpdaterPill.Parent, AppTitleBar))
        {
            _topUpdaterPill.Height = UseGlassChrome ? TopUpdaterPillHeightGlass : TopUpdaterPillHeightCompact;
            return;
        }

        _topUpdaterMatrixBitmap ??= BuildTopUpdaterMatrixBitmap();

        var inkBrush = ThemeColor(TopUpdaterTextColor.A, TopUpdaterTextColor.R, TopUpdaterTextColor.G, TopUpdaterTextColor.B);
        var fontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");

        _topUpdaterStatusText = new TextBlock
        {
            Text = "Aktualizuji",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            FontFamily = fontFamily,
            Foreground = inkBrush,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        };

        var fillBrush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0.5),
            EndPoint = new Windows.Foundation.Point(1, 0.5)
        };
        fillBrush.GradientStops.Add(new GradientStop { Color = TopUpdaterFillStartColor, Offset = 0 });
        fillBrush.GradientStops.Add(new GradientStop { Color = TopUpdaterFillEndColor, Offset = 1 });

        _topUpdaterFill = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            Width = 0,
            Background = fillBrush,
            CornerRadius = new CornerRadius(3)
        };

        _topUpdaterTrack = new Border
        {
            Height = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Background = ThemeColor(TopUpdaterTrackColor.A, TopUpdaterTrackColor.R, TopUpdaterTrackColor.G, TopUpdaterTrackColor.B),
            BorderBrush = ThemeColor(TopUpdaterTrackBorderColor.A, TopUpdaterTrackBorderColor.R, TopUpdaterTrackBorderColor.G, TopUpdaterTrackBorderColor.B),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Child = _topUpdaterFill,
            Visibility = Visibility.Collapsed
        };
        _topUpdaterTrack.SizeChanged += (_, _) => UpdateTopUpdaterFillWidth();

        _topUpdaterRightText = new TextBlock
        {
            Text = "0%",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            FontFamily = fontFamily,
            Foreground = ThemeColor(TopUpdaterAccentTextColor.A, TopUpdaterAccentTextColor.R, TopUpdaterAccentTextColor.G, TopUpdaterAccentTextColor.B),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            TextAlignment = TextAlignment.Right,
            MinWidth = 34
        };

        var contentGrid = new Grid
        {
            Padding = new Thickness(12, 0, 12, 0),
            ColumnSpacing = 9,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(_topUpdaterStatusText, 0);
        Grid.SetColumn(_topUpdaterTrack, 1);
        Grid.SetColumn(_topUpdaterRightText, 2);
        contentGrid.Children.Add(_topUpdaterStatusText);
        contentGrid.Children.Add(_topUpdaterTrack);
        contentGrid.Children.Add(_topUpdaterRightText);

        var glassHighlightBrush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0.5, 0),
            EndPoint = new Windows.Foundation.Point(0.5, 1)
        };
        glassHighlightBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(26, 220, 255, 236), Offset = 0 });
        glassHighlightBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0, 220, 255, 236), Offset = 0.45 });

        var glassHighlight = new Border
        {
            Background = glassHighlightBrush,
            CornerRadius = new CornerRadius(14),
            Margin = new Thickness(1, 0, 1, 0),
            IsHitTestVisible = false
        };

        _topUpdaterHoverLayer = new Border
        {
            Background = ThemeColor(255, 111, 240, 162),
            Opacity = 0,
            CornerRadius = new CornerRadius(14),
            IsHitTestVisible = false
        };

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

    private void ApplyTopUpdaterAvailableVisual(AppUpdateManifest manifest)
    {
        if (_topUpdaterPill == null || _topUpdaterStatusText == null || _topUpdaterTrack == null || _topUpdaterRightText == null)
            return;

        string publicVersion = RuntimeVersionInfo.PublicVersion(manifest.Version);
        _topUpdaterStatusText.Text = $"Aktualizace {publicVersion}";
        _topUpdaterTrack.Visibility = Visibility.Collapsed;
        _topUpdaterRightText.Visibility = Visibility.Visible;
        _topUpdaterRightText.Text = "Instalovat";
        _topUpdaterRightText.MinWidth = 0;

        string tip = $"Dostupná nová verze Glass Optimizer {publicVersion}.\nKliknutím spustíš stažení a tichou instalaci.";
        if (!string.IsNullOrWhiteSpace(manifest.Changelog))
        {
            string firstLine = manifest.Changelog.Trim().Split('\n')[0].Trim();
            if (firstLine.Length > 120) firstLine = firstLine[..120] + "…";
            tip += "\n" + firstLine;
        }
        ToolTipService.SetToolTip(_topUpdaterPill, tip);
    }


}
