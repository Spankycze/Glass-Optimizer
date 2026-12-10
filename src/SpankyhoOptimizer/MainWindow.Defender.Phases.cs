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

    private bool BuildDefenderCacheAttachPhase(CancellationToken token, bool tamper)
    {
        if (TryAttachDefenderPageCache(tamper))
        {
            if (_defenderModulesHost != null && _defenderModulesHost.Children.Count < _tweaks.Count)
            {
                _defenderModulesIndex = _defenderModulesHost.Children.Count;
                ScheduleDefenderModules(token);
            }
            if (_defenderActionsHost is { Children.Count: 0 })
                ScheduleDefenderActions(tamper, token);
            UpdateDefenderStaticStatus();
            return true;
        }
        return false;
    }

    private (long HeroMs, long StatusMs, long ShellMs) BuildDefenderStaticShellPhase(CancellationToken token, bool tamper, System.Diagnostics.Stopwatch phase, long tamperMs)
    {
        long heroMs = 0;
        long statusMs = 0;
        bool deferStaticShell = _defenderStaticHero == null || _defenderStaticTamper != tamper;
        if (deferStaticShell)
        {
            var staticShellHost = new StackPanel { Spacing = 10 };
            ContentStack.Children.Add(staticShellHost);
            int shellGeneration = _navigationGeneration;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (token.IsCancellationRequested ||
                    shellGeneration != _navigationGeneration ||
                    _section != "defender" ||
                    staticShellHost.Children.Count > 0)
                    return;

                var shellPerf = System.Diagnostics.Stopwatch.StartNew();
                EnsureDefenderStaticShell(tamper);
                TryAddToPanel(staticShellHost, _defenderStaticHero!);
                long deferredHeroMs = shellPerf.ElapsedMilliseconds;
                TryAddToPanel(staticShellHost, _defenderStaticStatus!);
                long deferredStatusMs = shellPerf.ElapsedMilliseconds - deferredHeroMs;
                LogService.Info("performance",
                    $"DEFENDER_STATIC_SHELL_DEFERRED heroMs={deferredHeroMs} statusMs={deferredStatusMs} totalMs={shellPerf.ElapsedMilliseconds}");
            });
        }
        else
        {
            AttachDefenderStaticShell(tamper, out heroMs, out statusMs);
        }
        long shellMs = phase.ElapsedMilliseconds - tamperMs;
        return (heroMs, statusMs, shellMs);
    }
}

