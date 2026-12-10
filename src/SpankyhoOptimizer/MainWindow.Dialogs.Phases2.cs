using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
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

public sealed partial class MainWindow : Window
{

    private void ScheduleStorageActionsPhase(StackPanel host, CancellationToken token, int generation)
    {
        void ReleaseQueueTicket()
        {
            if (ReferenceEquals(_storageActionsQueuedHost, host) &&
                _storageActionsQueuedGeneration == generation)
            {
                _storageActionsQueuedHost = null;
                _storageActionsQueuedGeneration = 0;
            }
        }

        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            ReleaseQueueTicket();
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "storage" || !ReferenceEquals(_storageActionsHost, host) ||
                host.Children.Count > 0) return;

            var sw = Stopwatch.StartNew();
            AddElementToSubHost(host, EnsureStorageActionsCard());
            SchedulePageScrollPolicyRefresh();
        }))
            ReleaseQueueTicket();
    }
}
