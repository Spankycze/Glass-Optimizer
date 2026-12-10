using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private bool TrySkipRedundantSameSectionNavigationPhase(string key)
    {
        if (key == "network" && _networkPageCache != null)
        {
            DateTime now = DateTime.UtcNow;
            string tweakCacheKey = "network|";
            bool tweakFresh = _tweakCacheTime.TryGetValue(tweakCacheKey, out var detectedAt) &&
                              now - detectedAt <= TimeSpan.FromSeconds(90);
            bool panelsFresh = now - _networkCachedPanelsAt < TimeSpan.FromSeconds(20);
            return tweakFresh && panelsFresh;
        }

        if (key == "power" && _powerPageCacheAttached &&
            _powerPageCache is { Count: > 0 } &&
            DateTime.UtcNow - _powerPageCacheAt <= TimeSpan.FromSeconds(12))
            return true;

        // System pages already own live, refreshable page caches. Re-entering
        // the exact same section must be a true no-op; rebuilding/reattaching
        // the same WinUI tree repeatedly grows native wrapper high-water memory.
        if (key == "system" && _systemPageCache is { Count: > 0 } &&
            _systemVirtualRowsCache != null && _systemVirtualMapCache != null)
            return true;

        if (key == "ui" &&
            _uiPageCache is { Count: > 0 } &&
            _uiVirtualRowsCache is { Length: 86 } &&
            _uiVirtualMapCache != null &&
            DateTime.UtcNow - _uiPageCacheUsedAt <= TimeSpan.FromMinutes(3))
            return true;

        return false;
    }
}
