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
    private FrameworkElement BuildNetworkHeroIllustration()
    {
        var grid = new Grid { Width = 300, Height = 142, HorizontalAlignment = HorizontalAlignment.Right };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        Border Node(string label, string detail)
        {
            var stack = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(OverviewGlowIcon("network", 20, NetworkAccentBrush()));
            stack.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, FontSize = 11, Foreground = TextPrimaryBrush(), HorizontalAlignment = HorizontalAlignment.Center });
            stack.Children.Add(new TextBlock { Text = detail, FontSize = 10.5, Foreground = TextSecondaryBrush(), HorizontalAlignment = HorizontalAlignment.Center });
            return new Border
            {
                Background = SectionCardBackgroundBrush(),
                BorderBrush = SectionBorderBrush(),
                BorderThickness = new Thickness(_darkTheme ? 1.2 : 1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(10),
                Child = stack
            };
        }

        FrameworkElement Link()
        {
            var line = new Grid { VerticalAlignment = VerticalAlignment.Center, Height = 20 };
            line.Children.Add(new Border { Height = 2, Background = AccentSoftBrush(), VerticalAlignment = VerticalAlignment.Center });
            line.Children.Add(new Border
            {
                Width = 8, Height = 8, CornerRadius = new CornerRadius(4),
                Background = AccentBrush(), HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });
            return line;
        }

        var pc = Node("PC", "Ethernet");
        Grid.SetColumn(pc, 0); grid.Children.Add(pc);
        var link1 = Link(); Grid.SetColumn(link1, 1); grid.Children.Add(link1);
        var router = Node("ROUTER", "Gateway"); Grid.SetColumn(router, 2); grid.Children.Add(router);
        var link2 = Link(); Grid.SetColumn(link2, 3); grid.Children.Add(link2);
        var internet = Node("INTERNET", "DNS / MTU"); Grid.SetColumn(internet, 4); grid.Children.Add(internet);

        return grid;
    }

    private async Task HydrateNetworkHeroAsync(CancellationToken token)
    {
        int generation = _navigationGeneration;
        var heroState = _networkHeroState;
        try
        {
            // These services may deserialize a persisted cache or perform
            // native probe setup synchronously before returning a Task. Keep
            // those initial synchronous costs off the WinUI dispatcher.
            var (nic, latency) = await Task.Run(async () =>
            {
                var nicTask = SystemInsightService.GetActiveNetworkAsync(token);
                // Share the existing four-sample ICMP measurement cache with live panels.
                var latencyTask = NetworkDiagnosticsService.MeasureAsync(samples: 4, token: token);
                await Task.WhenAll(nicTask, latencyTask).ConfigureAwait(false);
                return (await nicTask.ConfigureAwait(false),
                    await latencyTask.ConfigureAwait(false));
            }, token).ConfigureAwait(false);
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "network" || heroState == null || !ReferenceEquals(_networkHeroState, heroState)) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration ||
                    _section != "network" || heroState == null || !ReferenceEquals(_networkHeroState, heroState)) return;
                string nextText = nic == null
                    ? "Aktivní adaptér nenalezen."
                    : $"{nic.Description} • {nic.SpeedMbps:0} Mb/s • MTU {nic.Mtu}" +
                      (latency.Received > 0 ? $" • {latency.AvgMs:0.0} ms" : string.Empty);
                if (!string.Equals(heroState.Text, nextText, StringComparison.Ordinal))
                    heroState.Text = nextText;
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogService.Error("network", "Network hero hydration failed", ex);
        }
    }

    private FrameworkElement BuildNetworkMetricTile(string label, string value, string detail, string brushKey = "SpankyInfoBrush")
    {
        var stack = new StackPanel { Spacing = 3 };
        stack.Children.Add(new TextBlock { Text = label.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = TextSecondaryBrush(), CharacterSpacing = 70 });
        stack.Children.Add(new TextBlock { Text = value, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = UiBrush(brushKey), TextWrapping = TextWrapping.Wrap });
        stack.Children.Add(new TextBlock { Text = detail, FontSize = 10.5, Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap });
        return new Border
        {
            Background = SectionCardBackgroundBrush(),
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(_darkTheme ? 1.2 : 1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(12, 9, 12, 9),
            Child = stack
        };
    }

    private void RefreshNetworkDnsDashboardStatus()
    {
        if (_networkDnsStatus == null) return;
        _networkDnsStatus.Text =
            DnsProfileService.GetActiveDnsSummary() +
            $" • {DnsBenchmarkCatalog.Servers.Length} resolverů v katalogu" +
            (DnsProfileService.HasRollbackSnapshot ? " • rollback připraven" : string.Empty);
    }

    private FrameworkElement BuildMtuPacketGraphic()
    {
        var root = new Grid { ColumnSpacing = 9, Margin = new Thickness(0, 2, 0, 2) };
        for (int i = 0; i < 3; i++) root.ColumnDefinitions.Add(new ColumnDefinition());

        Border Packet(string title, string detail, double width, bool accent, bool fragmented, int column)
        {
            var stack = new StackPanel { Spacing = 6 };
            stack.Children.Add(new TextBlock { Text = title, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = accent ? AccentBrush() : TextPrimaryBrush() });
            var packetRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Height = 16 };
            if (fragmented)
            {
                packetRow.Children.Add(new Border { Width = width * .46, Height = 10, CornerRadius = new CornerRadius(4), Background = UiBrush("SpankyWarningBrush") });
                packetRow.Children.Add(new Border { Width = width * .46, Height = 10, CornerRadius = new CornerRadius(4), Background = UiBrush("SpankyWarningBrush") });
            }
            else
            {
                packetRow.Children.Add(new Border { Width = width, Height = 10, CornerRadius = new CornerRadius(4), Background = accent ? AccentBrush() : AccentSoftBrush() });
            }
            stack.Children.Add(packetRow);
            stack.Children.Add(new TextBlock { Text = detail, FontSize = 10.5, Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap });
            var card = new Border
            {
                Background = SectionCardBackgroundBrush(),
                BorderBrush = accent ? AccentBrush() : SectionBorderBrush(),
                BorderThickness = new Thickness(_darkTheme ? 1.15 : 1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 8, 10, 8),
                Child = stack
            };
            Grid.SetColumn(card, column);
            return card;
        }

        root.Children.Add(Packet("Menší paket", "Kompatibilní, ale s vyšším overheadem.", 54, false, false, 0));
        root.Children.Add(Packet("Optimální", "Největší stabilní paket bez fragmentace.", 92, true, false, 1));
        root.Children.Add(Packet("Příliš velký", "Fragmentace nebo ztráta na trase.", 90, false, true, 2));
        return root;
    }

    private void RenderDnsDashboardChart(StackPanel host, IReadOnlyList<DnsBenchmarkResult>? results)
    {
        host.Children.Clear();
        host.Children.Add(new TextBlock
        {
            Text = "TOP 5 RESOLVERŮ",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            CharacterSpacing = 80,
            Foreground = TextSecondaryBrush()
        });

        var top = new List<DnsBenchmarkResult>(5);
        if (results != null)
        {
            foreach (DnsBenchmarkResult item in results)
            {
                if (item.IsAlive && string.IsNullOrWhiteSpace(item.Error) && !item.RedirectsNxDomain)
                    top.Add(item);
            }
            top.Sort(static (a, b) =>
            {
                int score = b.OverallScore.CompareTo(a.OverallScore);
                return score != 0 ? score : a.AverageMs.CompareTo(b.AverageMs);
            });
            if (top.Count > 5)
                top.RemoveRange(5, top.Count - 5);
        }

        RenderDnsDashboardChartPhase(host, top);
    }
}