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
    private async Task DelayDetachedNavigationHostCleanupAsync(int pendingHostsAtSchedule)
    {
        try
        {
            var queuedAt = System.Diagnostics.Stopwatch.StartNew();
            while (!_windowLifetimeCts.IsCancellationRequested)
            {
                TimeSpan idleFor = DateTime.UtcNow - _lastNavigationUtc;
                if (ShouldBeginDetachedHostCleanup(idleFor, queuedAt.Elapsed, pendingHostsAtSchedule))
                    break;

                TimeSpan remainingQuiet = TimeSpan.FromMilliseconds(140) - idleFor;
                TimeSpan remainingDeadline = TimeSpan.FromMilliseconds(420) - queuedAt.Elapsed;
                TimeSpan wait = remainingQuiet < remainingDeadline ? remainingQuiet : remainingDeadline;
                if (wait < TimeSpan.FromMilliseconds(20))
                    wait = TimeSpan.FromMilliseconds(20);
                await Task.Delay(wait, _windowLifetimeCts.Token).ConfigureAwait(false);
            }
            if (_windowLifetimeCts.IsCancellationRequested) return;

            if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                ReleaseDetachedNavigationCleanup();
                // A queued WinUI callback may run after Window.Closed has invalidated native XAML peers.
                if (_windowLifetimeCts.IsCancellationRequested)
                    return;
                ScheduleDetachedNavigationHostCleanup();
            }))
                ReleaseDetachedNavigationCleanup();
        }
        catch (OperationCanceledException)
        {
            ReleaseDetachedNavigationCleanup();
        }
    }

    private void ScheduleDetachedNavigationHostCleanup(bool delayFirstFrame = false)
    {
        if (_windowLifetimeCts.IsCancellationRequested)
            return;
        if (_detachedNavigationHosts.Count == 0 || !TryReserveDetachedNavigationCleanup())
            return;
        if (delayFirstFrame)
        {
            SafeTaskService.Forget(DelayDetachedNavigationHostCleanupAsync(_detachedNavigationHosts.Count), "navigation", "Deferred detached host cleanup");
            return;
        }

        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            ReleaseDetachedNavigationCleanup();
            // Never dereference native Children after CleanupWindowResources cancels the window lifetime.
            if (_windowLifetimeCts.IsCancellationRequested)
                return;
            if (_detachedNavigationHosts.Count == 0)
                return;

            var host = _detachedNavigationHosts.Peek();
            int removeCount = DetachedNavigationCleanupPolicy.RemoveCount(
                host.Children.Count, _detachedNavigationHosts.Count);
            for (int i = 0; i < removeCount; i++)
            {
                int index = host.Children.Count - 1;
                var child = host.Children[index];
                _cachedElementAttachHosts.Remove(child);
                host.Children.RemoveAt(index);
            }

            if (host.Children.Count == 0)
            {
                _detachedNavigationHosts.Dequeue();
                if (_contentLayerHost.Children.Contains(host))
                    _contentLayerHost.Children.Remove(host);
                if (_recycledNavigationHost == null && !ReferenceEquals(host, ContentStack))
                    _recycledNavigationHost = host;
            }

            ScheduleDetachedNavigationHostCleanup();
        }))
            ReleaseDetachedNavigationCleanup();
    }

    private void SchedulePinnedPowerHostIdleDetach()
    {
        if (System.Threading.Interlocked.CompareExchange(ref _powerHostIdleDetachQueued, 1, 0) != 0)
            return;
        SafeTaskService.Forget(DetachPinnedPowerHostAfterQuietAsync(), "navigation", "Power host idle detach");
    }

    private async Task DetachPinnedPowerHostAfterQuietAsync()
    {
        try
        {
            await Task.Delay(PowerHostIdleDetachDelay, _windowLifetimeCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            System.Threading.Interlocked.Exchange(ref _powerHostIdleDetachQueued, 0);
            return;
        }

        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            System.Threading.Interlocked.Exchange(ref _powerHostIdleDetachQueued, 0);
            if (_windowLifetimeCts.IsCancellationRequested) return;
            var pinned = _persistentPowerHost;
            if (pinned == null || ReferenceEquals(pinned, ContentStack) ||
                pinned.Visibility != Visibility.Collapsed) return;
            if (DateTime.UtcNow - _lastNavigationUtc < PowerHostIdleDetachDelay)
            {
                SchedulePinnedPowerHostIdleDetach();
                return;
            }
            if (_contentLayerHost.Children.Contains(pinned))
                _contentLayerHost.Children.Remove(pinned);
        }))
            System.Threading.Interlocked.Exchange(ref _powerHostIdleDetachQueued, 0);
    }

    // A recycled host that is still attached or re-adopted as a pinned/current host
    // would make Children.Add throw COMException 0x800F1000 (element already has a parent).
    private StackPanel TakeRecycledNavigationHost(out bool recycled)
    {
        var host = _recycledNavigationHost;
        _recycledNavigationHost = null;
        recycled = host != null &&
            host.Parent == null &&
            host.Children.Count == 0 &&
            !ReferenceEquals(host, ContentStack) &&
            !ReferenceEquals(host, _persistentPowerHost) &&
            !ReferenceEquals(host, _persistentSystemHost);
        return recycled ? host! : new StackPanel { Spacing = 0 };
    }

    // Reusing a host formerly collapsed for native cleanup must explicitly
    // restore Visibility. Opacity=1 alone does not make WinUI layout it.
    internal static void ActivateRecycledNavigationHost(StackPanel host)
    {
        if (host.Children.Count != 0)
            throw new InvalidOperationException("Recycled navigation host was not empty.");
        host.Visibility = Visibility.Visible;
        host.IsHitTestVisible = true;
        host.Opacity = 1;
    }

    private void ClearNavigationHostsFast(string previousSection, string nextSection)
    {
        if (ClearNavigationParkPhase(previousSection, nextSection)) return;
        ClearNavigationClearPhase(previousSection);
        ClearNavigationReusePhase(nextSection);
    }
}
