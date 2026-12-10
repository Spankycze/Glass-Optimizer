using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    internal async Task RunDeferredTitlebarSmokeAsyncPhase()
    {
        double headerHeight = HeaderCard.Height;
        double pageTop = _pageScroll?.Margin.Top ?? -1;
        double rootWidth = RootGrid.ActualWidth;
        double rootHeight = RootGrid.ActualHeight;
        await Task.Delay(120);
        double afterHeaderHeight = HeaderCard.Height;
        double afterPageTop = _pageScroll?.Margin.Top ?? -1;
        double afterRootWidth = RootGrid.ActualWidth;
        double afterRootHeight = RootGrid.ActualHeight;
        if (Math.Abs(afterHeaderHeight - headerHeight) > 0.5 ||
            Math.Abs(afterPageTop - pageTop) > 0.5)
        {
            LogService.Info("performance",
                $"TITLEBAR_GEOMETRY_DRIFT header={headerHeight:0.##}->{afterHeaderHeight:0.##} pageTop={pageTop:0.##}->{afterPageTop:0.##} root={rootWidth:0.##}x{rootHeight:0.##}->{afterRootWidth:0.##}x{afterRootHeight:0.##}");
            throw new InvalidOperationException("Titlebar/header geometry changed after first render.");
        }

        if (_heroImageFrame == null ||
            Math.Abs(_heroImageFrame.Margin.Top) > 0.1 ||
            Math.Abs(_heroImageFrame.Height - HeaderCard.Height) > 0.5)
            throw new InvalidOperationException(
                $"Hero/titlebar seam invariant broken: heroTop={_heroImageFrame?.Margin.Top ?? -1:0.##} heroH={_heroImageFrame?.Height:0.##}/{HeaderCard.Height:0.##}.");
        // Native hit-testing must cover the hero without stealing sidebar
        // navigation or Windows caption buttons after titlebar registration.
        VerifyHeroDragRegions();

        LogService.Info("TITLEBAR_STABLE_SMOKE_OK customTransparent=true syncActivation=true stableGeometry=true heroUnderTitlebar=true");
    }
}
