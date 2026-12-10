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

    private bool ClearNavigationParkPhase(string previousSection, string nextSection)
    {
        // Power's cache TTL is shorter than the periodic global trim. Drop an
        // expired pinned native tree before any new Power host can replace it.
        if (_persistentPowerHost != null && !IsPowerPageCacheFresh())
            InvalidatePowerPageCache();

        if (string.Equals(previousSection, "system", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(nextSection, "system", StringComparison.OrdinalIgnoreCase) &&
            _systemPageCache is { Count: 1 } && _systemVirtualRowsCache != null &&
            ReferenceEquals(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(_systemPageCache[0]), ContentStack) &&
            ContentStack.Children.Count == 1)
        {
            // Keep the existing cached WinUI tree in the visual layer, but
            // collapsed and not hit-testable. No element detachment takes place.
            var systemHost = ContentStack;
            systemHost.IsHitTestVisible = false;
            systemHost.Visibility = Visibility.Collapsed;
            _persistentSystemHost = systemHost;
            ContentStack = TakeRecycledNavigationHost(out bool recycled);
            if (ContentStack.Children.Count != 0)
                throw new InvalidOperationException("Recycled navigation host was not empty.");
            ContentStack.Visibility = Visibility.Visible;
            ContentStack.IsHitTestVisible = true;
            _contentLayerHost.Children.Add(ContentStack);
            if (recycled) _reusedNavigationHosts++;
            return true;
        }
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

    private void ClearNavigationClearPhase(string previousSection)
    {
        if (ContentStack.Children.Count > 0)
        {
            // Most compact sections have few/lightweight roots, so clear
            // them in place. GPU is the exception: its three/four direct
            // roots contain a deep native stats + driver visual tree, and
            // clearing only those few roots synchronously was observed at
            // 61ms during GPU cancellation navigation. Reuse the existing
            // deferred host-cleanup path for GPU regardless of root count.
            if (ContentStack.Children.Count <= 8 &&
                !string.Equals(previousSection, "gpu", StringComparison.OrdinalIgnoreCase))
            {
                ContentStack.Children.Clear();
                _inPlaceNavigationClears++;
            }
            else
            {
                // Heavy pages keep the deferred first-frame teardown so
                // navigation remains responsive. Reuse a previously cleaned
                // host when possible, never a host that still owns children.
                var oldContent = ContentStack;
                oldContent.IsHitTestVisible = false;
                oldContent.Opacity = 0;

                var replacement = TakeRecycledNavigationHost(out bool recycled);
                ActivateRecycledNavigationHost(replacement);
                _contentLayerHost.Children.Add(replacement);
                ContentStack = replacement;
                if (recycled) _reusedNavigationHosts++;
                QueueDetachedNavigationHostCleanup(oldContent);
            }
        }

        if (TopActions.Children.Count > 0)
            TopActions.Children.Clear();
        if (SubSelectorHost.Children.Count > 0)
            SubSelectorHost.Children.Clear();
        if (SubSelectorHost.Visibility != Visibility.Collapsed)
            SubSelectorHost.Visibility = Visibility.Collapsed;
    }

    private void ClearNavigationReusePhase(string nextSection)
    {
        if (string.Equals(nextSection, "system", StringComparison.OrdinalIgnoreCase) &&
            _persistentSystemHost != null && _systemPageCache is { Count: 1 } &&
            _systemVirtualRowsCache != null && _systemVirtualMapCache != null)
        {
            // The ordinary navigation path has already emptied or replaced
            // ContentStack. Recycle that empty host, then reveal the existing
            // system visual tree without removing or reattaching its children.
            var unusedHost = ContentStack;
            if (unusedHost.Children.Count != 0)
                throw new InvalidOperationException("Navigation host not empty before pinned system reuse.");
            if (_contentLayerHost.Children.Contains(unusedHost))
                _contentLayerHost.Children.Remove(unusedHost);
            if (_recycledNavigationHost == null)
                _recycledNavigationHost = unusedHost;
            ContentStack = _persistentSystemHost;
            ContentStack.Visibility = Visibility.Visible;
            ContentStack.IsHitTestVisible = true;
        }
        else if (string.Equals(nextSection, "power", StringComparison.OrdinalIgnoreCase) &&
            _persistentPowerHost != null && IsPowerPageCacheFresh())
        {
            var unusedHost = ContentStack;
            if (unusedHost.Children.Count != 0)
                throw new InvalidOperationException("Navigation host not empty before pinned power reuse.");
            // The pinned host itself may be the current (in-place cleared) host; never recycle it.
            if (!ReferenceEquals(unusedHost, _persistentPowerHost))
            {
                if (_contentLayerHost.Children.Contains(unusedHost))
                    _contentLayerHost.Children.Remove(unusedHost);
                if (_recycledNavigationHost == null)
                    _recycledNavigationHost = unusedHost;
            }
            ContentStack = _persistentPowerHost;
            if (!_contentLayerHost.Children.Contains(ContentStack))
                _contentLayerHost.Children.Add(ContentStack);
            ContentStack.Visibility = Visibility.Visible;
            ContentStack.IsHitTestVisible = true;
        }
    }
}

