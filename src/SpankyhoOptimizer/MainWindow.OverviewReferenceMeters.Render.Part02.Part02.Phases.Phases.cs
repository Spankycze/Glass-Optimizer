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

    private Border BuildReferenceMainChartPlotTailPhase(Grid root, Grid display)
    {
        _referenceCpuPlotHost=new Canvas{Height=ReferenceBasePlotHeight,MinWidth=150,
            Background=ThemeColor(42,3,17,38),
            IsHitTestVisible=false,
            Clip = new RectangleGeometry()
        };
        for(int j=0;j<=4;j++){
            var line=new Line{Stroke=ReferenceColor(38,84,126),
                StrokeThickness=.65,Opacity=.75,Y1=j*24.25,Y2=j*24.25};
            _referenceCpuPlotHost.Children.Add(line);
            _referencePlotGridLines.Add(line);
        }
        // 39 grid lines share ONE UI Path instead of 39 FrameworkElements.
        // Native LineGeometry objects change only when the plot resizes.
        var verticalLines = new GeometryGroup();
        for(int j=1;j<40;j++){
            var vertical = new LineGeometry {
                StartPoint = new Windows.Foundation.Point(0,0),
                EndPoint = new Windows.Foundation.Point(0,99)
            };
            verticalLines.Children.Add(vertical);
            _referenceVerticalGridLines.Add(vertical);
        }
        _referenceCpuPlotHost.Children.Add(new Path {
            Stroke = ReferenceColor(26,69,109), StrokeThickness = .6,
            Opacity = .6, Data = verticalLines, IsHitTestVisible = false
        });
        _referenceCpuArea = new OverviewSegmentedChart(null,
            new LinearGradientBrush {
                StartPoint=new Windows.Foundation.Point(.5,0),
                EndPoint=new Windows.Foundation.Point(.5,1),
                GradientStops = {
                    new GradientStop { Color=Windows.UI.Color.FromArgb(95,0,150,255),Offset=0 },
                    new GradientStop { Color=Windows.UI.Color.FromArgb(32,0,106,220),Offset=.52 },
                    new GradientStop { Color=Windows.UI.Color.FromArgb(0,0,66,165),Offset=1 }
                }
            });
        _referenceCpuGlow = new OverviewSegmentedChart(
            ThemeColor(74,0,170,255));
        _referenceCpuGlow.Visual.StrokeThickness = 7;
        _referenceCpuPlot = new OverviewSegmentedChart(ReferenceColor(0,198,255));
        _referenceCpuPlot.Visual.StrokeThickness = 2.65;
        _referenceCpuPlotHost.Children.Add(_referenceCpuArea.Visual);
        _referenceCpuPlotHost.Children.Add(_referenceCpuGlow.Visual);
        _referenceCpuPlotHost.Children.Add(_referenceCpuPlot.Visual);
        _referenceCpuPlotHost.SizeChanged+=(_,e)=>{
            if(_referenceCpuPlotHost.Clip is RectangleGeometry clip)
                clip.Rect = new Windows.Foundation.Rect(0,0,
                    Math.Max(0,e.NewSize.Width),Math.Max(0,e.NewSize.Height));
            RenderReferenceMainPlot();
        };
        Grid.SetColumn(_referenceCpuPlotHost,2);
        display.Children.Add(_referenceCpuPlotHost);
        Grid.SetRow(display,1);root.Children.Add(display);
        var xCaption=ReferenceText("Posledních 60 sekund",10.5,ReferenceColor(172,198,226));
        xCaption.Margin = new Thickness(138,0,0,0);
        Grid.SetRow(xCaption,2);root.Children.Add(xCaption);
        var card=ReferenceCard(root,168,ReferenceCpuAccent());
        card.Tag="ReferenceOverviewMainChart";
        return card;
    }
}

