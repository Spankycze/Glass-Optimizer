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
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private bool ClearNavigationParkPhasePhase(string previousSection, string nextSection)
    {
        if (string.Equals(previousSection, "power", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(nextSection, "power", StringComparison.OrdinalIgnoreCase) &&
            CanParkPowerPageCache())
        {
            var powerHost = ContentStack;
            powerHost.IsHitTestVisible = false;
            powerHost.Visibility = Visibility.Collapsed;
            _persistentPowerHost = powerHost;
            // Keep the loaded tree during rapid navigation; only detach the
            // complete host when the user has been idle long enough.
            SchedulePinnedPowerHostIdleDetach();
            ContentStack = TakeRecycledNavigationHost(out bool recycled);
            if (ContentStack.Children.Count != 0)
                throw new InvalidOperationException("Recycled navigation host was not empty.");
            ContentStack.Visibility = Visibility.Visible;
            ContentStack.IsHitTestVisible = true;
            _contentLayerHost.Children.Add(ContentStack);
            if (recycled) _reusedNavigationHosts++;
            return true;
        }
        return false;
    }
}
