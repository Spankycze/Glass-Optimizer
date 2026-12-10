using System;
using System.Linq;
using System.Collections.Generic;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Media.Animation;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

// Live, native WinUI overview components. No image backgrounds, fake percentages
// or per-frame polling. Data comes from the existing 2-second metrics worker.

public sealed partial class MainWindow
{
    private OverviewSegmentedChart? _referenceCpuPlot;
    private OverviewSegmentedChart? _referenceCpuArea;
    private OverviewSegmentedChart? _referenceCpuGlow;
    private readonly List<LineGeometry> _referenceVerticalGridLines = new();
    private readonly List<Windows.Foundation.Point> _referenceRawPlotPoints = new(64);
    private double _referenceGridWidth = double.NaN;
    private double _referenceGridHeight = double.NaN;
    private Canvas? _referenceCpuPlotHost;
    private TextBlock[]? _referencePlotYTickLabels;
    private Canvas? _referencePlotYTicksHost;
    private Canvas? _referenceNetworkPlotHost;
    private StackPanel? _referenceTemperatureRoot;
    private StackPanel? _overviewInlineSecondHistory;
    private double[]? _referenceBaseGaugeRowHeights;
    private const double ReferenceBasePlotHeight = 99;
    private const double ReferenceBaseSparkHeight = 42;
    private const double ReferenceBaseNetworkHeight = 33;
    private const double ReferenceBaseInfoHeight = 78;
    private TextBlock? _referenceChartCpu, _referenceChartRam, _referenceChartGpu;
    private TextBlock? _referenceChartDisk, _referenceChartNetwork;
    private readonly record struct ReferenceHeaderTextKey(
        double? Cpu, double? Ram, double? Gpu, double? Disk,
        double? ClockMhz, double? GpuTemp, string? GpuLabel);
    private ReferenceHeaderTextKey? _referenceLastHeaderTextKey;
    private TextBlock? _referenceLeftUsage;
    private TextBlock? _referenceNetworkValue;
    private TextBlock? _referenceNetworkDetail;
    private TextBlock? _referenceNetworkFoot;
    private Button? _overviewInfoButton;
    private Flyout? _overviewInfoFlyout;
    private Grid? _overviewInfoCardsGrid;
    private Button? _overviewChangelogAction;
    private Polyline? _referenceNetworkSpark;
    private readonly Queue<double> _referenceNetworkHistory = new();
    private double _referenceNetworkLastTotal = double.NaN;
    private int _referenceNetworkSteadySamples;
    private double _referenceNetworkLastSparkWidth = double.NaN;
    private double _referenceNetworkLastSparkHeight = double.NaN;
    private Border[]? _referenceNetworkBlocks;
    private int _referenceNetworkLastLit = -1;
    private readonly record struct ReferenceNetworkTextState(
        double Down, double Up, bool Online, string Adapter);
    private ReferenceNetworkTextState? _referenceNetworkLastTextState;
    private string _referenceNetworkLastTotalLabel = "—";
    private TextBlock? _referenceCpuTemperature;
    private TextBlock? _referenceGpuTemperature;
    private Border[]? _referenceLeftBlocks;
    private int _referenceLeftLastLit = -1;
    private double? _referenceCpuClockMhz;
    private TextBlock? _referenceBoardTemperature;
    private Border[][]? _referenceTempBlocks;
    private readonly int[] _referenceTemperatureLastLit = { -1, -1, -1 };
    private DateTime _referenceLastPlotUtc;
    private double? _referenceSensorCpu;
    private double? _referenceSensorGpu;
    private double? _referenceSensorBoard;
    private int? _referenceSensorFanRpm;
    private readonly record struct TemperatureVisualState(
        double? Cpu, double? Gpu, double? Board, int? Fan);
    private TemperatureVisualState? _referenceLastRenderedTemperature;
    private TextBlock? _referenceSensorStatusText;
    private TextBlock? _referenceFanTelemetryText;

    private static SolidColorBrush ReferenceColor(byte r, byte g, byte b) => ThemeColor(r, g, b);
    private static readonly Dictionary<uint, Brush> ReferenceSurfaceCache = new(16);
    private static readonly Dictionary<uint, SolidColorBrush> ReferenceIconChipCache = new(12);
    private static Brush? _referenceRimBrush;

    private static SolidColorBrush ReferenceCpuAccent() => ReferenceColor(0, 204, 255);
    private static SolidColorBrush ReferenceRamAccent() => ReferenceColor(145, 113, 255);
    private static SolidColorBrush ReferenceGpuAccent() => ReferenceColor(226, 66, 238);
    private static SolidColorBrush ReferenceDiskAccent() => ReferenceColor(29, 227, 111);

    // Smoked-glass card surface with a top specular reflection and deep
    // translucent slate body over WinUI's native glass compositor.
    // All stops are static per card. No effects, per-frame allocation or timers.
    private static Brush ReferenceGlassSurface(SolidColorBrush? accent = null)
    {
        var hue = accent?.Color;
        byte red = (byte)Math.Clamp(22 + (hue?.R ?? 58) / 8, 22, 54);
        byte green = (byte)Math.Clamp(42 + (hue?.G ?? 140) / 6, 42, 82);
        byte blue = (byte)Math.Clamp(78 + (hue?.B ?? 220) / 4, 86, 144);
        byte topAlpha = UseGlassChrome ? (byte)68 : (byte)218;
        byte midAlpha = UseGlassChrome ? (byte)86 : (byte)226;
        byte lowerAlpha = UseGlassChrome ? (byte)110 : (byte)235;
        uint key = ((uint)topAlpha << 24) | ((uint)red << 16) | ((uint)green << 8) | blue;
        if (ReferenceSurfaceCache.TryGetValue(key, out var cached)) return cached;
        var brush = new LinearGradientBrush {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(0.85, 1),
            GradientStops = {
                new GradientStop {
                    Offset = 0,
                    Color = Windows.UI.Color.FromArgb(topAlpha, red, green, blue)
                },
                new GradientStop {
                    Offset = .48,
                    Color = Windows.UI.Color.FromArgb(
                        midAlpha, 10, 20, 38)
                },
                new GradientStop {
                    Offset = 1,
                    Color = Windows.UI.Color.FromArgb(
                        lowerAlpha, 5, 11, 24)
                }
            }
        };
        if (ReferenceSurfaceCache.Count >= 64) ReferenceSurfaceCache.Clear();
        ReferenceSurfaceCache[key] = brush;
        return brush;
    }

    private static Brush ReferenceThinRim() => _referenceRimBrush ??= new LinearGradientBrush {
        StartPoint = new Windows.Foundation.Point(0, 0),
        EndPoint = new Windows.Foundation.Point(0.25, 1),
        GradientStops = {
            new GradientStop {
                Offset = 0, Color = Windows.UI.Color.FromArgb(132, 192, 232, 255)
            },
            new GradientStop {
                Offset = .45, Color = Windows.UI.Color.FromArgb(56, 84, 164, 226)
            },
            new GradientStop {
                Offset = 1, Color = Windows.UI.Color.FromArgb(28, 36, 82, 134)
            }
        }
    };

    private TextBlock ReferenceText(string text, double size, SolidColorBrush? color = null, bool bold = false) =>
        new() {
            Text = text, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1, TextWrapping = TextWrapping.NoWrap,
            Foreground = color ?? ReferenceColor(232, 242, 255),
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
        };

    private Border ReferenceCard(
        UIElement content, double minHeight = 148, SolidColorBrush? accent = null)
    {
        // Reuse existing native-backed cards so light/dark glass and fast detach
        // behave consistently with all sections of Spankyho Optimizer.
        var card = BlackCard(content, minHeight);
        card.CornerRadius = new CornerRadius(17);
        card.BorderBrush = ReferenceThinRim();
        card.BorderThickness = new Thickness(1);
        // BlackCard adds 18 px around content by default. The design reference
        // uses ~12 px once; double padding squeezed three columns into tiny plots.
        if (card.Child is Grid layers && layers.Children.Count == 2 &&
            layers.Children[1] is Border contentPad)
        {
            contentPad.Padding = new Thickness(0);
            contentPad.Background = ReferenceGlassSurface(accent);
            contentPad.CornerRadius = card.CornerRadius;
        }
        else
        {
            card.Padding = new Thickness(0);
            card.Background = ReferenceGlassSurface(accent);
        }
        return card;
    }


    // Weakly keyed per-native-segment storyboard cache. The same 240ms
    // easing/From/To transition is reused when a value changes; detached
    // Overview trees do not remain rooted by the window.
    private CubicEase? _referenceSegmentEase;
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Border, ReferenceSegmentAnimation>
        _referenceSegmentAnimations = new();

    private sealed class ReferenceSegmentAnimation
    {
        private readonly Storyboard _storyboard = new();
        private readonly DoubleAnimation _animation;

        public ReferenceSegmentAnimation(Border target, CubicEase easing)
        {
            _animation = new DoubleAnimation {
                Duration = new Duration(TimeSpan.FromMilliseconds(240)),
                EasingFunction = easing
            };
            Storyboard.SetTarget(_animation, target);
            Storyboard.SetTargetProperty(_animation, "Opacity");
            _storyboard.Children.Add(_animation);
        }

        public void Begin(Border target, double from, double to)
        {
            _storyboard.Stop();
            target.Opacity = to;
            _animation.From = from;
            _animation.To = to;
            _storyboard.Begin();
        }
    }


}
