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
    private Border BuildFanRpmSurface(bool enabled, FanProfile profile)
    {
        var state = new FanRpmSurfaceState();
        BuildFanRpmTop(state, enabled, profile);
        BuildFanRpmActions(state, enabled, profile);
        BuildFanRpmAiSmart(state, enabled, profile);

        state.Body.Children.Add(new TextBlock
        {
            Text = "AI Smart Runtime běží čistě lokálně bez cloudu. Učí se baseline teploty, package power, loadu a RPM; předvídá růst teploty, hlídá anomálie a při AUTO65 upravuje otáčky s minimem 1620 RPM. Diablo Immortal dál drží Performance.",
            FontSize = 11,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });

        return BuildSectionSurface("usb", "Otáčky ventilátorů", "RPM místo procent • max 2100 RPM • profily • trvalé uložení", state.Body);
    }
}
