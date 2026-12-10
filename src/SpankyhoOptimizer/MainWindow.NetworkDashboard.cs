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
    private StackPanel? _networkDnsPanelHost;
    private bool _networkDnsPanelQueued;
    private int _networkDnsPanelQueuedGeneration = -1;
    private StackPanel? _networkDnsChartHost;
    private TextBlock? _networkDnsStatus;
    private TextBlock? _networkHeroState;
    private Grid? _networkHeroArtHost;
    private bool _networkHeroArtQueued;
    private int _networkHeroArtQueuedGeneration = -1;
    private TextBlock? _networkMtuStatus;
    private IReadOnlyList<DnsBenchmarkResult>? _lastDnsDashboardResults;

    private Border BuildNetworkDashboardHero(CancellationToken token)
    {
        var perf = System.Diagnostics.Stopwatch.StartNew();
        var root = new Grid { ColumnSpacing = 18, MinHeight = UseCompactSectionChrome ? 0 : 176 };
        root.ColumnDefinitions.Add(new ColumnDefinition());
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = UseCompactSectionChrome ? GridLength.Auto : new GridLength(320) });

        var left = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock
        {
            Text = "Internet / Síť",
            FontSize = UseCompactSectionChrome ? 26 : 22,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Segoe UI Variable Display, Segoe UI"),
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        });
        left.Children.Add(new TextBlock
        {
            Text = "Připojení, DNS, MTU a síťová karta v jednom přehledném dashboardu.",
            FontSize = 12.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });

        _networkHeroState = new TextBlock
        {
            Text = "Zjišťuji aktivní připojení…",
            FontSize = 11.5,
            Foreground = TextSecondaryBrush()
        };
        left.Children.Add(_networkHeroState);
        long shellMs = perf.ElapsedMilliseconds;

        var badges = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        badges.Children.Add(Badge("LIVE LINK", "SpankySuccessBrush"));
        badges.Children.Add(Badge("DNS", "SpankyInfoBrush"));
        badges.Children.Add(Badge("MTU", "SpankyInfoBrush"));
        badges.Children.Add(Badge("OVĚŘENO", "SpankySuccessBrush"));
        if (!UseCompactSectionChrome) left.Children.Add(badges);
        long badgesMs = perf.ElapsedMilliseconds;

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 5, 0, 0)
        };
        actions.Children.Add(PrimaryQuickButton("Automatické ladění AI", () => ShowSectionAsync("ai-runtime")));
        actions.Children.Add(QuickButton("Ruční nastavení sítě", ApplyNicPerformanceAsync));
        if (UseCompactSectionChrome && (RootGrid?.ActualWidth ?? StartupClientWidth) >= 1180)
        {
            Grid.SetColumn(actions, 1);
            actions.VerticalAlignment = VerticalAlignment.Center;
            root.Children.Add(actions);
        }
        else left.Children.Add(actions);
        long actionsMs = perf.ElapsedMilliseconds;

        root.Children.Add(left);
        var artHost = new Grid
        {
            Width = UseCompactSectionChrome ? 0 : 300,
            Height = UseCompactSectionChrome ? 0 : 142,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        _networkHeroArtHost = artHost;
        Grid.SetColumn(artHost, 1);
        if (!UseCompactSectionChrome) root.Children.Add(artHost);
        long artHostMs = perf.ElapsedMilliseconds;
        if (!UseCompactSectionChrome) ScheduleNetworkHeroIllustration(token);
        long artScheduleMs = perf.ElapsedMilliseconds;

        // Network cache deserialization and the first service calls can run
        // synchronously before their first await (observed 29-44ms on the UI
        // thread). HydrateNetworkHeroAsync offloads only data collection; the
        // final TextBlock update is still guarded and dispatched to the UI.
        var hydrateTask = HydrateNetworkHeroAsync(token);
        long hydrateTaskRunMs = perf.ElapsedMilliseconds;
        SafeTaskService.ForgetDeferred(
            hydrateTask,
            "network", "Network dashboard hero status");
        long deferredKickoffMs = perf.ElapsedMilliseconds;
        var card = UseCompactSectionChrome ? new Border { Tag = "workspace-intro", Padding = new Thickness(0,8,0,14), Margin = new Thickness(0,0,0,12), BorderBrush = _darkTheme ? GlassBorderBrush() : SectionBorderBrush(), BorderThickness = new Thickness(0,0,0,1), Child = root } : BuildDashboardCard(root, new Thickness(20, 17, 20, 17));
        long cardMs = perf.ElapsedMilliseconds;
        LogService.Info("performance",
            $"NETWORK_HERO_BUILD shellMs={shellMs} badgesMs={badgesMs - shellMs} actionsMs={actionsMs - badgesMs} artHostMs={artHostMs - actionsMs} artScheduleMs={artScheduleMs - artHostMs} taskRunMs={hydrateTaskRunMs - artScheduleMs} observeMs={deferredKickoffMs - hydrateTaskRunMs} kickoffMs={deferredKickoffMs - artHostMs} cardMs={cardMs - deferredKickoffMs} totalMs={cardMs}");
        return card;
    }

    private void ScheduleNetworkHeroIllustration(CancellationToken token)
    {
        Grid? host = _networkHeroArtHost;
        int generation = _navigationGeneration;
        if (host == null || host.Children.Count > 0 ||
            (_networkHeroArtQueued && _networkHeroArtQueuedGeneration == generation)) return;
        _networkHeroArtQueued = true;
        _networkHeroArtQueuedGeneration = generation;
        bool accepted = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (generation != _navigationGeneration ||
                _networkHeroArtQueuedGeneration != generation ||
                !ReferenceEquals(_networkHeroArtHost, host)) return;
            _networkHeroArtQueued = false;
            _networkHeroArtQueuedGeneration = -1;
            if (token.IsCancellationRequested || _section != "network" ||
                host.Children.Count > 0) return;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            host.Children.Add(BuildNetworkHeroIllustration());
            LogService.Info("performance", $"NETWORK_HERO_ART_DEFERRED ms={sw.ElapsedMilliseconds}");
        });
        if (!accepted && _networkHeroArtQueuedGeneration == generation &&
            ReferenceEquals(_networkHeroArtHost, host))
        {
            _networkHeroArtQueued = false;
            _networkHeroArtQueuedGeneration = -1;
        }
    }


}
