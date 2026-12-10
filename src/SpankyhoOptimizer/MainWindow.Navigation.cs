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

public sealed partial class MainWindow : Window
{
    private Task NavigateMainSectionFromUiAsync(string section)
    {
        if (string.Equals(_section, section, StringComparison.OrdinalIgnoreCase))
            return Task.CompletedTask;
        return ShowSectionAsync(section);
    }

    private Task NavigateSubSectionFromUiAsync(string section, string sub)
    {
        bool sameSection = string.Equals(_section, section, StringComparison.OrdinalIgnoreCase);
        if (sameSection && string.Equals(_sub, sub, StringComparison.Ordinal))
            return Task.CompletedTask;

        _sub = sub;
        // A changed sub-tab within the same section must not be mistaken for
        // a redundant sidebar click. Keep the fast skip for unchanged tabs.
        return ShowSectionAsync(section, forceNavigation: sameSection);
    }


    private async Task ShowSectionAsync(string key, bool forceNavigation = false)
    {
        var (routingHandled, routedKey) = await NavigationRoutingPhaseAsync(key, forceNavigation);
        if (routingHandled) return;
        var setup = NavigationSetupPhase();
        await NavigationBodyPhaseAsync(routedKey, setup.Generation, setup.Sw, setup.Token,
            setup.OriginalNavigationHost, setup.OriginalNavigationHostReset, setup.CancelMs, setup.NavigationCts);
    }

    private DispatcherTimer? _pageScrollSettleTimer;
    private EventHandler<object>? _pageScrollSettleTimerTickHandler;
    private long _lastPageScrollResizeTicks;
    private const int PageScrollResizeQuietMilliseconds = 110;


}
