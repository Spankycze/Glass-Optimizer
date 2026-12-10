using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void UpdateDefenderStaticStatus()
    {
        if (_defenderStatusRows.Count == 0) return;
        int off = 0;
        int unknown = 0;
        foreach (var module in DefenderStatusModules)
        {
            if (!_defenderStatusRows.TryGetValue(module.Id, out var value)) continue;
            var tweak = _tweaks.FirstOrDefault(x => x.Id == module.Id);
            if (tweak is not { IsLoaded: true })
            {
                unknown++;
                value.Text = "Nezjištěno";
                value.Foreground = TextSecondaryBrush();
            }
            else if (tweak.Current)
            {
                off++;
                value.Text = "Vypnuto";
                value.Foreground = UiBrush("SpankyWarningBrush");
            }
            else
            {
                value.Text = "Zapnuto";
                value.Foreground = UiBrush("SpankySuccessBrush");
            }
        }

        if (_defenderStatusSummary == null) return;
        _defenderStatusSummary.Text = unknown > 0
            ? $"Nezjištěno: {unknown}/{DefenderStatusModules.Length}"
            : off > 0
                ? $"{off} z {DefenderStatusModules.Length} vypnuto"
                : "Vše zapnuto";
        _defenderStatusSummary.Foreground = off > 0
            ? UiBrush("SpankyWarningBrush")
            : unknown > 0 ? TextSecondaryBrush() : UiBrush("SpankySuccessBrush");
    }

    private void AttachDefenderStaticShell(bool tamper, out long heroMs, out long statusMs)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        EnsureDefenderStaticShell(tamper);

        AttachCachedElement(_defenderStaticHero!);
        heroMs = sw.ElapsedMilliseconds;

        AttachCachedElement(_defenderStaticStatus!);
        statusMs = sw.ElapsedMilliseconds - heroMs;
    }

    private void ScheduleDefenderModules(CancellationToken token)
    {
        StackPanel? host = _defenderModulesHost;
        if (_defenderModulesQueued || host == null || host.Children.Count >= _tweaks.Count) return;
        int generation = _navigationGeneration;
        _defenderModulesIndex = Math.Max(_defenderModulesIndex, host.Children.Count);
        _defenderModulesQueued = true;
        QueueDefenderModuleBatch(token, generation, host);
    }

    private void QueueDefenderModuleBatch(CancellationToken token, int generation, StackPanel host)
    {
        // A rejected low-priority enqueue must release the queued flag, or the
        // deferred module list can never be scheduled again in this session.
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "defender" ||
                !ReferenceEquals(_defenderModulesHost, host))
            {
                _defenderModulesQueued = false;
                return;
            }

            _defenderModulesIndex = Math.Max(_defenderModulesIndex, host.Children.Count);
            if (_defenderModulesIndex >= _tweaks.Count)
            {
                _defenderModulesQueued = false;
                return;
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            int start = _defenderModulesIndex;
            int end = Math.Min(start + 1, _tweaks.Count);
            for (int i = start; i < end; i++)
                host.Children.Add(CreateTweakCard(_tweaks[i]));
            _defenderModulesIndex = end;


            if (_defenderModulesIndex < _tweaks.Count)
                SafeTaskService.Forget(
                    QueueNextDefenderModuleBatchAsync(token, generation, host),
                    "defender",
                    "Deferred Defender module pacing");
            else
                _defenderModulesQueued = false;
        })) _defenderModulesQueued = false;
    }

    private async Task QueueNextDefenderModuleBatchAsync(CancellationToken token, int generation, StackPanel host)
    {
        try
        {
            await Task.Delay(8, token).ConfigureAwait(false);
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "defender" ||
                !ReferenceEquals(_defenderModulesHost, host))
                return;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () => QueueDefenderModuleBatch(token, generation, host));
        }
        catch (OperationCanceledException) { }
    }


}
