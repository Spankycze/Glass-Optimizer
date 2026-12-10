using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private sealed class DnsBenchmarkPopupState
    {
        internal required CancellationTokenSource PopupCts { get; init; }
        internal CancellationToken PopupToken { get; set; }
        internal Grid Overlay { get; set; } = null!;
        internal Border Card { get; set; } = null!;
        internal bool PopupClosed { get; set; }
        internal bool BenchmarkFinished { get; set; }
        internal CancellationTokenRegistration NavigationCloseRegistration { get; set; }
        internal DnsCatalogUpdateResult CatalogStatus { get; set; }
        internal StackPanel Root { get; set; } = null!;
        internal TextBlock Status { get; set; } = null!;
        internal TextBlock Detail { get; set; } = null!;
        internal Border Track { get; set; } = null!;
        internal Border Fill { get; set; } = null!;
        internal TextBlock SummaryText { get; set; } = null!;
        internal ComboBox Filter { get; set; } = null!;
        internal StackPanel ResultsHost { get; set; } = null!;
        internal TextBlock ResultsTitle { get; set; } = null!;
        internal DnsBenchmarkResult[] FinalResults { get; set; } = Array.Empty<DnsBenchmarkResult>();
        internal StackPanel ApplyPanel { get; set; } = null!;
        internal ComboBox ResolverPicker { get; set; } = null!;
        internal Border ApplyPreview { get; set; } = null!;
        internal TextBlock ApplyPreviewText { get; set; } = null!;
        internal Border AppliedState { get; set; } = null!;
        internal TextBlock AppliedStateTitle { get; set; } = null!;
        internal TextBlock AppliedStateDetails { get; set; } = null!;
        internal DnsBenchmarkResult[] ApplicableResults { get; set; } = Array.Empty<DnsBenchmarkResult>();
        internal StackPanel Actions { get; set; } = null!;
        internal Button CancelButton { get; set; } = null!;
        internal Button? RollbackButton { get; set; }
        internal Button? ApplyBestButton { get; set; }
        internal Button? ApplyFastestButton { get; set; }
        internal Button? ApplySelectedButton { get; set; }
        internal StackPanel ApplyActions { get; set; } = null!;
        internal Border Footer { get; set; } = null!;
        internal StackPanel FooterStack { get; set; } = null!;
        internal Button? TopClose { get; set; }
    }

    private void DnsClosePopup(DnsBenchmarkPopupState state)
    {
            if (state.PopupClosed) return;
            state.PopupClosed = true;
            try { state.PopupCts.Cancel(); } catch (ObjectDisposedException) { }
            UnmountDialog(state.Overlay);
            state.NavigationCloseRegistration.Dispose();
            if (state.BenchmarkFinished) state.PopupCts.Dispose();
    }

    private void BuildDnsProgressResults(DnsBenchmarkPopupState state)
    {
        state.Root = new StackPanel { Spacing = 14 };

        var head = CreateDialogHeader("DNS benchmark",
            $"{state.CatalogStatus.Count} resolverů • DNS-Hop • dvoufázový test • automatický TOP výběr");

        var headerSectionStack = new StackPanel { Spacing = 12 };
        headerSectionStack.Children.Add(head);
        headerSectionStack.Children.Add(BuildPageSummaryStrip(
            ("Katalog", state.CatalogStatus.Count.ToString(), "SpankyInfoBrush"),
            ("UDP/TCP", state.CatalogStatus.UdpTcp.ToString(), "SpankyInfoBrush"),
            ("DoH/DoT", $"{state.CatalogStatus.Doh}/{state.CatalogStatus.Dot}", "SpankyInfoBrush"),
            ("Rollback", DnsProfileService.HasRollbackSnapshot ? "Ano" : "Ne", DnsProfileService.HasRollbackSnapshot ? "SpankySuccessBrush" : "SpankyInfoBrush")));
        state.Root.Children.Add(headerSectionStack);
        state.Status = new TextBlock
        {
            Text = "Připravuji test DNS…",
            FontSize = 13.5,
            Foreground = TextPrimaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        state.Detail = new TextBlock
        {
            Text = "0 / 0",
            FontSize = 12,
            Foreground = TextSecondaryBrush()
        };
        var progressSectionStack = new StackPanel { Spacing = 10 };
        progressSectionStack.Children.Add(state.Status);
        progressSectionStack.Children.Add(state.Detail);

        state.Track = new Border
        {
            Height = 8,
            CornerRadius = new CornerRadius(4),
            Background = GlassTrackBrush(),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        state.Fill = new Border
        {
            Width = 0,
            Height = 8,
            CornerRadius = new CornerRadius(4),
            Background = ProgressBrush(),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        state.Track.Child = state.Fill;
        progressSectionStack.Children.Add(state.Track);

        var summary = new Border
        {
            Background = DialogInnerSurfaceBrush(),
            BorderBrush = DialogNeutralBorderBrush(),
            BorderThickness = new Thickness(_darkTheme ? 1.15 : 1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12)
        };
        state.SummaryText = new TextBlock
        {
            Text = "Čekám na první výsledky…",
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        summary.Child = state.SummaryText;
        progressSectionStack.Children.Add(summary);
        var progressSection = new Border
        {
            Background = DialogInnerStrongBrush(),
            BorderBrush = DialogNeutralBorderBrush(),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(14),
            
            Child = progressSectionStack
        };
        progressSection.Translation = new System.Numerics.Vector3(0, 0, 6);
        state.Root.Children.Add(progressSection);

        var resultsHeader = new Grid { ColumnSpacing = 10 };
        resultsHeader.ColumnDefinitions.Add(new ColumnDefinition());
        resultsHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        state.ResultsTitle = new TextBlock
        {
            Text = "Průběžné TOP výsledky",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center
        };
        resultsHeader.Children.Add(state.ResultsTitle);

        state.Filter = new ComboBox { MinWidth = 150, Visibility = Visibility.Collapsed };
        foreach (string value in new[] { "Vše", "UDP/TCP", "DoH", "DoT", "DoQ", "DNSSEC", "Bez hijacku", "IPv4", "IPv6" })
            state.Filter.Items.Add(new ComboBoxItem { Content = value, Tag = value });
        state.Filter.SelectedIndex = 0;
        Grid.SetColumn(state.Filter, 1);
        resultsHeader.Children.Add(state.Filter);

        state.ResultsHost = new StackPanel { Spacing = 5 };
        var resultsScroll = new ScrollViewer
        {
            Content = state.ResultsHost,
            MaxHeight = 220,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var resultsSectionStack = new StackPanel { Spacing = 10 };
        resultsSectionStack.Children.Add(resultsHeader);
        resultsSectionStack.Children.Add(resultsScroll);
        var resultsSection = new Border
        {
            Background = DialogInnerStrongBrush(),
            BorderBrush = DialogNeutralBorderBrush(),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(14),
            
            Child = resultsSectionStack
        };
        resultsSection.Translation = new System.Numerics.Vector3(0, 0, 6);
        state.Root.Children.Add(resultsSection);
    }

    private void RenderDnsFinalResults(DnsBenchmarkPopupState state)
    {
            string selected = (state.Filter.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Vše";
            IEnumerable<DnsBenchmarkResult> query = state.FinalResults;
            query = selected switch
            {
                "UDP/TCP" => query.Where(x => x.Protocol == DnsResolverProtocol.UdpTcp),
                "DoH" => query.Where(x => x.Protocol == DnsResolverProtocol.Doh),
                "DoT" => query.Where(x => x.Protocol == DnsResolverProtocol.Dot),
                "DoQ" => query.Where(x => x.Protocol == DnsResolverProtocol.Doq),
                "DNSSEC" => query.Where(x => x.SupportsDnssec),
                "Bez hijacku" => query.Where(x => !x.RedirectsNxDomain),
                "IPv4" => query.Where(x => IPAddress.TryParse(x.Address, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork),
                "IPv6" => query.Where(x => IPAddress.TryParse(x.Address, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6),
                _ => query
            };

            state.ResultsHost.Children.Clear();
            foreach (var item in query.Take(60))
            {
                state.ResultsHost.Children.Add(InsightRow(
                    $"{item.Name} • {item.Address}",
                    $"{item.Protocol} • {item.AverageMs:0.0} ms avg • jitter {item.JitterMs:0.0} ms • score {item.OverallScore:0.0} • {item.HealthStatus}"));
            }
    }

    private void BuildDnsApplyPanel(DnsBenchmarkPopupState state)
    {
        state.ApplyPanel = new StackPanel { Spacing = 8, Visibility = Visibility.Collapsed };
        var applyLabel = new TextBlock
        {
            Text = "Použít DNS",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        };
        state.ResolverPicker = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = "Vyber DNS pro primární + sekundární adresu",
            MinWidth = 420
        };
        state.ApplyPreview = new Border
        {
            Background = DialogInnerSurfaceBrush(),
            BorderBrush = DialogNeutralBorderBrush(),
            BorderThickness = new Thickness(_darkTheme ? 1.15 : 1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 8, 10, 8),
            Visibility = Visibility.Collapsed
        };
        state.ApplyPreviewText = new TextBlock
        {
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        state.ApplyPreview.Child = state.ApplyPreviewText;

        state.AppliedState = new Border
        {
            Background = DialogInnerSurfaceBrush(),
            BorderBrush = DialogNeutralBorderBrush(),
            BorderThickness = new Thickness(_darkTheme ? 1.15 : 1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Visibility = Visibility.Collapsed
        };
        var appliedStateStack = new StackPanel { Spacing = 4 };
        state.AppliedStateTitle = new TextBlock
        {
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        };
        state.AppliedStateDetails = new TextBlock
        {
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        appliedStateStack.Children.Add(state.AppliedStateTitle);
        appliedStateStack.Children.Add(state.AppliedStateDetails);
        state.AppliedState.Child = appliedStateStack;

        state.ApplyPanel.Children.Add(applyLabel);
        state.ApplyPanel.Children.Add(state.ResolverPicker);
        state.ApplyPanel.Children.Add(state.ApplyPreview);
        state.ApplyPanel.Children.Add(state.AppliedState);
        state.Root.Children.Add(state.ApplyPanel);
    }

    private void UpdateDnsResolverPreview(DnsBenchmarkPopupState state)
    {
            if (state.ResolverPicker.SelectedItem is not ComboBoxItem item || item.Tag is not DnsBenchmarkResult selected)
            {
                state.ApplyPreview.Visibility = Visibility.Collapsed;
                return;
            }

            var plan = BuildDnsApplyPlan(selected, state.ApplicableResults);
            state.ApplyPreview.Visibility = Visibility.Visible;
            state.ApplyPreviewText.Text =
                $"Po Apply → Provider: {selected.Name} • Primary DNS: {plan.Primary} • Secondary DNS: {plan.Secondary}" +
                (plan.IPv6.Length > 0 ? $" • IPv6: {string.Join(", ", plan.IPv6)}" : string.Empty);
    }
}

