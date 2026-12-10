using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;
using Windows.UI;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private (Border Surface, StackPanel ModeRow, ComboBox EffectBox) BuildRgbStudioSurface(
        bool enabled,
        FanProfile profile)
    {
        var (body, effectBox, modeRow, selectedEffectIndex) = BuildRgbStudioHeaderPhase(enabled, profile);
        var (hex, speed, brightness, direction) = BuildRgbStudioControlsPhase(body, enabled, profile);
        return BuildRgbStudioActionsPhase(body, effectBox, modeRow, selectedEffectIndex, hex, speed, brightness, direction, enabled, profile);
    }
}
