using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void AttachStorageStaticShellPhase(CancellationToken token, out long heroMs, out long metricsMs)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();

        if (_storageStaticHero != null && _storageStaticMetrics != null)
        {
            // Reattaching the built host keeps the 10px static spacing. Until the visual tree is
            // realised neither VisualTreeHelper nor Parent reports it as the elements' owner, so
            // AttachCachedElement cannot release it and moving the children one by one throws
            // 0x800F1000 on the next Add.
            if (_storageStaticShellHost is { Children.Count: 2 } builtShell)
            {
                AttachCachedElement(builtShell);
                heroMs = sw.ElapsedMilliseconds;
                metricsMs = 0;
                return;
            }

            // A shell dropped without cleanup still owns the cached pair; release it there first.
            if (_storageStaticShellHost != null)
            {
                _storageStaticShellHost.Children.Remove(_storageStaticHero);
                _storageStaticShellHost.Children.Remove(_storageStaticMetrics);
            }
            _storageStaticShellHost = null;
            _storageStaticShellQueuedGeneration = 0;

            AttachCachedElement(_storageStaticHero);
            heroMs = sw.ElapsedMilliseconds;
            AttachCachedElement(_storageStaticMetrics);
            metricsMs = sw.ElapsedMilliseconds - heroMs;
            return;
        }

        _storageStaticShellHost = new StackPanel
        {
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        ContentStack.Children.Add(_storageStaticShellHost);
        ScheduleStorageStaticShell(_storageStaticShellHost, token);

        heroMs = sw.ElapsedMilliseconds;
        metricsMs = 0;
    }
}

