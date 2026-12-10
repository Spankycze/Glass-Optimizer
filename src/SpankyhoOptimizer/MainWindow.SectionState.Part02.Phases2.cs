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

    private void ScheduleDetachedNavigationHostCleanupPhase()
    {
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
}
