using System;
using SpankyhoOptimizer.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private static Brush OverviewLiquidSurface() => UseGlassChrome
        ? GlassGradient(Windows.UI.Color.FromArgb(30, 213, 235, 249), Windows.UI.Color.FromArgb(9, 55, 88, 112))
        : SurfaceElevatedBrush();
    private static Brush OverviewLiquidEdge() => UseGlassChrome ? GlassEdgeBrush() : BorderThemeBrush();
    private static Brush OverviewLiquidInset() => UseGlassChrome ? ThemeColor(20, 226, 244, 255) : SurfaceBrush();
    private Border BlackCard(UIElement child, double minHeight = 0)
    {
        var radius = new CornerRadius(UseGlassChrome ? 26 : 16);
        UIElement content = child;
        Brush background = OverviewLiquidSurface();

        if (UseGlassChrome)
        {
            var layers = new Grid();
            layers.Children.Add(CreateNativeGlassElement(radius));
            // One native Border is enough for BOTH tint and padded content.
            // Its background is still painted above native acrylic and behind
            // child content, identical layer order with one less XAML visual.
            layers.Children.Add(new Border
            {
                Background = OverviewLiquidSurface(),
                CornerRadius = radius,
                Padding = new Thickness(18),
                Child = child
            });
            content = layers;
            background = ThemeColor(0, 0, 0, 0);
        }

        var card = new Border
        {
            Background = background, BorderBrush = OverviewLiquidEdge(),
            BorderThickness = UseGlassChrome ? new Thickness(1) : new Thickness(0, 1, 0, 1), CornerRadius = radius,
            Padding = UseGlassChrome ? new Thickness(0) : new Thickness(18), MinHeight = minHeight, Child = content
        };
        AttachHoverMotion(card, 1.004f);
        return ApplySurfaceDepth(card);
    }

    // Elevate only major surfaces. WinUI ThemeShadow can be shared by multiple
    // UIElements; the translation depth belongs to each Border, not the shadow.
    // Avoid one separate native ThemeShadow projection for every glass card.
    private static ThemeShadow? _sharedSurfaceShadow;
    private static Border ApplySurfaceDepth(Border card)
    {
        if (_darkTheme)
        {
            card.Shadow = _sharedSurfaceShadow ??= new ThemeShadow();
            card.Translation = new System.Numerics.Vector3(0, 0, 8);
        }
        return card;
    }

    private Border BuildBlackOverviewHeader()
    {
        _heroBackgroundImage = null;
        HeroTextPanel = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Top };
        PageTitle = new TextBlock
        {
            Text = "Přehled",
            FontSize = 30,
            LineHeight = 34,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Segoe UI Variable Display, Segoe UI"),
            FontWeight = FontWeights.Bold,
            Foreground = TextPrimaryBrush()
        };
        PageSubtitle = new TextBlock
        {
            Text = "Výkon, hardware a stav systému na jednom místě",
            FontSize = 13,
            LineHeight = 18,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        };
        HeroTextPanel.Children.Add(PageTitle);
        HeroTextPanel.Children.Add(PageSubtitle);

        var body = new Grid { Margin = new Thickness(26, _darkTheme ? 41 : 36, 20, 15) };
        body.Children.Add(HeroTextPanel);
        var frame = new Border { Background = UseGlassChrome ? ThemeColor(0,0,0,0) : SurfaceAltBrush(), Child = body, IsHitTestVisible = false };
        _heroImageFrame = frame;
        var root = new Grid(); root.Children.Add(frame);
        _heroActionButtonReady = true;
        return new Border { Background = UseGlassChrome ? ThemeColor(0,0,0,0) : SurfaceAltBrush(), Child = root };
    }

    private Border BuildBlackTelemetryCard(string label, string subtitle, SolidColorBrush accent, out GaugeRefs refs)
    {
        return BuildBlackTelemetryCardPhase(label, subtitle, accent, out refs);
    }

    private void VerifyOverviewLiquidCards()
    {
        if (!UseGlassChrome) return;
        if (_overviewTelemetryGrid?.Children.Count != 6) throw new InvalidOperationException("Six reference telemetry cards required.");
        foreach (var gauge in new[] { _cpuGauge, _gpuGauge, _ramGauge, _diskGauge })
        {
            if (gauge == null || gauge.SparkHost.Background is not SolidColorBrush { Color.A: 0 })
                throw new InvalidOperationException("Overview plot acquired an opaque surface.");
            if (gauge.ValueText.FontSize > 34 || gauge.StatusBadge.CornerRadius.TopLeft < 12)
                throw new InvalidOperationException("Overview compact glass typography/geometry regressed.");
        }

        foreach (var child in _overviewTelemetryGrid.Children)
        {
            if (child is not Border card ||
                card.Background is not SolidColorBrush { Color.A: 0 } ||
                card.Child is not Grid layers ||
                layers.Children.Count < 2 ||
                layers.Children[0] is not SystemBackdropElement)
                throw new InvalidOperationException("Overview telemetry card lost its native glass layer.");
        }

        LogService.Info("visual-qa", "OVERVIEW_LIQUID_SURFACE_OK channels=6 plots=transparent nativeGlass=true compactText=true");
    }
    private readonly System.Collections.Generic.Dictionary<string, Microsoft.UI.Xaml.Media.Imaging.BitmapImage> _blackHardwareSources = new();

    private Image BlackHardwareVisual(string asset, int index)
    {
        if (!_blackHardwareSources.TryGetValue(asset, out var source))
        {
            source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage
            {
                DecodePixelWidth = 128,
                UriSource = new Uri(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Hardware", asset + ".png"))
            };
            _blackHardwareSources[asset] = source;
        }
        return new Image
        {
            Name = "OverviewHardwareVisual" + index, Source = source, Height = 108,
            Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Stretch,
            IsHitTestVisible = false
        };
    }

}
