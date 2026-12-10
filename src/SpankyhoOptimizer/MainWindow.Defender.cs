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
    private static readonly (string Id, string Label)[] DefenderStatusModules =
    {
        ("def.rt", "Real-time ochrana"),
        ("def.cloud", "Cloud protection"),
        ("def.net", "Network Protection"),
        ("def.smartscreen", "SmartScreen"),
        ("def.firewall", "Firewall")
    };

    private StackPanel? _defenderModulesHost;
    private bool _defenderModulesQueued;
    private int _defenderModulesIndex;
    private StackPanel? _defenderActionsHost;
    private bool _defenderActionsQueued;

    private async Task BuildDefenderPageAsync(CancellationToken token)
    {
        const string defenderCatalogKey = "defender|";
        if (!_tweakCache.TryGetValue(defenderCatalogKey, out _tweaks))
            _tweakCache[defenderCatalogKey] = _tweaks = CatalogService.GetTweaks("defender");

        var phase = System.Diagnostics.Stopwatch.StartNew();
        bool tamper = WindowsActions.IsTamperProtectionOn();
        long tamperMs = phase.ElapsedMilliseconds;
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
            return;
        }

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

    private void EnsureDefenderStaticShell(bool tamper)
    {
        if (_defenderStaticHero == null || _defenderStaticStatus == null || _defenderStaticTamper != tamper)
        {
            if (_defenderStaticHero?.Parent is Panel p1) p1.Children.Remove(_defenderStaticHero);
            if (_defenderStaticStatus?.Parent is Panel p2) p2.Children.Remove(_defenderStaticStatus);
            _defenderStaticHero = null;
            _defenderStaticStatus = null;
            _defenderStaticTamper = tamper;

            var heroActions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center
            };
            heroActions.Children.Add(QuickButton("Otevřít Windows Security", () =>
            {
                ProcessRunner.Open("windowsdefender://threatsettings");
                return Task.CompletedTask;
            }));

            _defenderStaticHero = BuildModernSectionHero(
                "defender",
                "Microsoft Defender",
                "Stav ochrany z reálného read-backu Windows. Pokročilé moduly i vratné akce jsou níže.",
                "SECURITY",
                tamper ? "Tamper Protection zapnutý" : "Tamper Protection nezjištěný",
                heroActions);

            _defenderStaticStatus = BuildDefenderProtectionCard();
        }

        UpdateDefenderStaticStatus();
    }

    private Border BuildDefenderProtectionCard()
    {
        _defenderStatusRows.Clear();
        var stack = new StackPanel { Spacing = 6 };

        var header = new Grid { ColumnSpacing = 10 };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock
        {
            Text = "Stav ochrany",
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        });
        _defenderStatusSummary = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextSecondaryBrush(),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(_defenderStatusSummary, 1);
        header.Children.Add(_defenderStatusSummary);
        stack.Children.Add(header);

        foreach (var module in DefenderStatusModules)
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock
            {
                Text = module.Label,
                FontSize = 12.5,
                Foreground = TextPrimaryBrush(),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var value = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextSecondaryBrush(),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(value, 1);
            row.Children.Add(value);
            _defenderStatusRows[module.Id] = value;
            stack.Children.Add(row);
        }

        return BuildDashboardCard(stack, new Thickness(16, 12, 16, 12));
    }


}
