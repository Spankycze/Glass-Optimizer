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

    private void BuildDefenderPageTailPhase(CancellationToken token)
    {
        var phase = System.Diagnostics.Stopwatch.StartNew();
        bool tamper = WindowsActions.IsTamperProtectionOn();
        long tamperMs = phase.ElapsedMilliseconds;
        if (BuildDefenderCacheAttachPhase(token, tamper)) return;
        var (heroMs, statusMs, shellMs) = BuildDefenderStaticShellPhase(token, tamper, phase, tamperMs);
        _defenderModulesHost = new StackPanel { Spacing = 6 };
        var defenderModulesShellHost = new StackPanel();
        ContentStack.Children.Add(defenderModulesShellHost);
        int modulesGeneration = _navigationGeneration;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested ||
                modulesGeneration != _navigationGeneration ||
                _section != "defender" ||
                defenderModulesShellHost.Children.Count > 0)
                return;

            _defenderModulesCard = BuildDashboardExpander(
                "Pokročilé moduly",
                "Real-time • behavior • cloud • PUA • Network Protection • CFA • SmartScreen • Firewall",
                _defenderModulesHost);
            defenderModulesShellHost.Children.Add(_defenderModulesCard);
        });
        long modulesMs = phase.ElapsedMilliseconds - tamperMs - shellMs;

        _defenderActionsHost = new StackPanel { Spacing = 10 };
        var defenderActionsShellHost = new StackPanel();
        ContentStack.Children.Add(defenderActionsShellHost);
        int actionsGeneration = _navigationGeneration;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested ||
                actionsGeneration != _navigationGeneration ||
                _section != "defender" ||
                defenderActionsShellHost.Children.Count > 0)
                return;

            _defenderActionsCard = BuildDashboardExpander(
                "Pokročilé akce",
                "Vratné akce • bod obnovení • následná kontrola",
                _defenderActionsHost);
            defenderActionsShellHost.Children.Add(_defenderActionsCard);
        });
        long actionsMs = phase.ElapsedMilliseconds - tamperMs - shellMs - modulesMs;
        long tailStartMs = phase.ElapsedMilliseconds;
        UpdateDirtyState();
        long dirtyMs = phase.ElapsedMilliseconds - tailStartMs;
        CaptureDefenderPageCache(tamper);
        long captureMs = phase.ElapsedMilliseconds - tailStartMs - dirtyMs;
        ScheduleDefenderModules(token);
        ScheduleDefenderActions(tamper, token);
        long scheduleMs = phase.ElapsedMilliseconds - tailStartMs - dirtyMs - captureMs;
        var defenderCutoff = DateTime.UtcNow - TimeSpan.FromSeconds(20);
        bool defenderStale = _tweaks.Any(x => !x.IsLoaded || !x.LastVerifiedUtc.HasValue || x.LastVerifiedUtc.Value < defenderCutoff);
        long staleMs = phase.ElapsedMilliseconds - tailStartMs - dirtyMs - captureMs - scheduleMs;
        if (defenderStale)
        {
            var detectSnapshot = _tweaks.ToArray();
            int detectGeneration = _navigationGeneration;
            if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (token.IsCancellationRequested ||
                    detectGeneration != _navigationGeneration ||
                    _section != "defender") return;
                SafeTaskService.Forget(
                    DetectDefenderAndRefreshAsync(detectSnapshot, detectGeneration, token),
                    "defender",
                    "Background Defender detect");
            }))
            {
                SafeTaskService.Forget(
                    DetectDefenderAndRefreshAsync(detectSnapshot, detectGeneration, token),
                    "defender",
                    "Background Defender detect fallback");
            }
        }
        long kickoffMs = phase.ElapsedMilliseconds - tailStartMs - dirtyMs - captureMs - scheduleMs - staleMs;
        LogService.Info("performance",
            $"DEFENDER_UI_PHASE tamperMs={tamperMs} heroMs={heroMs} statusMs={statusMs} shellMs={shellMs} modulesMs={modulesMs} actionsMs={actionsMs} dirtyMs={dirtyMs} captureMs={captureMs} scheduleMs={scheduleMs} staleMs={staleMs} kickoffMs={kickoffMs} totalMs={phase.ElapsedMilliseconds} tweaks={_tweaks.Count}");
    }
}

