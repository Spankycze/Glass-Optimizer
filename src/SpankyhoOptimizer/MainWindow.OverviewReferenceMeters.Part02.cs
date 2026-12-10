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

public sealed partial class MainWindow
{
    private StackPanel ReferenceHeaderIcon(string label, SolidColorBrush accent)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        string tag = label switch {
            "CPU" => "system", "RAM" => "components", "GPU" => "gpu",
            "Úložiště" => "storage", "Síť" => "network", _ => "power"
        };
        uint chipKey = ((uint)accent.Color.R << 16) | ((uint)accent.Color.G << 8) | accent.Color.B;
        if (!ReferenceIconChipCache.TryGetValue(chipKey, out var chipBg))
        {
            if (ReferenceIconChipCache.Count >= 24) ReferenceIconChipCache.Clear();
            chipBg = new SolidColorBrush(Windows.UI.Color.FromArgb(
                38, accent.Color.R, accent.Color.G, accent.Color.B));
            ReferenceIconChipCache[chipKey] = chipBg;
        }
        var iconFrame = new Border {
            Width = 36, Height = 36,
            CornerRadius = new CornerRadius(10),
            Background = chipBg,
            Child = SectionIcon(tag, 22),
            VerticalAlignment = VerticalAlignment.Center
        };
        p.Children.Add(iconFrame);
        p.Children.Add(ReferenceText(label, 15, ReferenceColor(235, 245, 255), true));
        return p;
    }

    private void ReferenceUpdateSegments(Border[]? blocks, int lit, ref int last)
    {
        if (blocks == null) return;
        lit = Math.Clamp(lit, 0, blocks.Length);
        if (last == lit) return;
        int first = last < 0 ? 0 : Math.Min(last, lit);
        int end = last < 0 ? blocks.Length : Math.Max(last, lit);
        for (int i = first; i < end; i++)
        {
            var block = blocks[i];
            double to = i < lit ? 1.0 : .27;
            double from = block.Opacity;
            if (Math.Abs(from - to) < .001) continue;
            if (!_referenceSegmentAnimations.TryGetValue(block, out var animation))
            {
                animation = new ReferenceSegmentAnimation(block,
                    _referenceSegmentEase ??= new CubicEase { EasingMode = EasingMode.EaseOut });
                _referenceSegmentAnimations.Add(block, animation);
            }
            animation.Begin(block, from, to);
        }
        last = lit;
    }

    private Border BuildReferenceGauge(string label, SolidColorBrush accent, out GaugeRefs refs)
    {
        var (root, sparkRow, trend, value, sparkHost, sparkFill, spark, dot) = BuildReferenceGaugeHeaderPhase(label, accent);
        var (secondary, blocks, blockGrid, status, badge, filler, min, avg, peak) = BuildReferenceGaugeBlocksPhase(root, label, accent);
        return BuildReferenceGaugeFinishPhase(root, sparkRow, trend, value, sparkHost, sparkFill, spark, dot, secondary, blocks, blockGrid, status, badge, filler, min, avg, peak, accent, label, out refs);
    }

    private Border BuildReferenceNetworkCard()
    {
        // Rebuilt cards must receive the current labels, even if counters
        // match the last values published to the previous visual tree.
        _referenceNetworkLastTextState = null;
        var accent = ReferenceColor(9, 186, 255);
        var root = new StackPanel { Spacing = 7, Padding = new Thickness(12, 10, 12, 10) };
        var heading = ReferenceHeaderIcon("Síť", accent);
        root.Children.Add(heading);
        var content = new Grid { ColumnSpacing = 8 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition());
        _referenceNetworkValue = ReferenceText("0 Mb/s", 28, accent, true);
        content.Children.Add(_referenceNetworkValue);
        var plot = new Canvas { Height = ReferenceBaseNetworkHeight, MinWidth = 80, IsHitTestVisible = false,
            Clip = new RectangleGeometry() };
        _referenceNetworkPlotHost = plot;
        _referenceNetworkLastSparkWidth = double.NaN;
        _referenceNetworkLastSparkHeight = double.NaN;
        _referenceNetworkSteadySamples = 0;
        _referenceNetworkLastTotal = double.NaN;
        _referenceNetworkSpark = new Polyline { Stroke = accent, StrokeThickness = 2.1,
            StrokeLineJoin = PenLineJoin.Round };
        plot.Children.Add(_referenceNetworkSpark);
        plot.SizeChanged += (_, e) => {
            if (plot.Clip is RectangleGeometry clip)
                clip.Rect = new Windows.Foundation.Rect(0, 0,
                    Math.Max(0,e.NewSize.Width), Math.Max(0,e.NewSize.Height));
            RenderReferenceNetworkSpark(plot);
        };
        Grid.SetColumn(plot, 1); content.Children.Add(plot);
        root.Children.Add(content);
        _referenceNetworkDetail = ReferenceText("↓ —  ↑ —", 10.5, ReferenceColor(196, 218, 240));
        root.Children.Add(_referenceNetworkDetail);
        var track = new Grid { ColumnSpacing = 2, Height = 14 };
        for (int i=0;i<22;i++)track.ColumnDefinitions.Add(new ColumnDefinition());
        _referenceNetworkBlocks = new Border[22];
        var networkBorderBrush = ThemeColor(92, accent.Color.R, accent.Color.G, accent.Color.B);
        for(int i=0;i<22;i++){
            var block = new Border { CornerRadius = new CornerRadius(2),
                Background = accent, BorderBrush = networkBorderBrush,
                BorderThickness = new Thickness(.6), Opacity = .24 };
            Grid.SetColumn(block,i);track.Children.Add(block);
            _referenceNetworkBlocks[i] = block;
        }
        root.Children.Add(track);
        _referenceNetworkFoot = ReferenceText("Načítám adaptér…", 10.5, ReferenceColor(170, 226, 232));
        root.Children.Add(_referenceNetworkFoot);
        var card = ReferenceCard(root, accent: accent);
        card.Tag = "ReferenceOverviewMeter:Network";
        return card;
    }
}
