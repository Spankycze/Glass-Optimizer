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

    private static Brush ReferenceGlassSurfacePhase(byte red, byte green, byte blue, byte topAlpha, byte midAlpha, byte lowerAlpha, uint key)
    {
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
}
