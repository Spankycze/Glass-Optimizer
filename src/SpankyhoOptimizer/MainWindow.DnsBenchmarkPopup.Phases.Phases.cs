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

    private void BuildDnsProgressHeaderPhase(DnsBenchmarkPopupState state)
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
    }

    private void BuildDnsProgressResultsSectionPhase(DnsBenchmarkPopupState state)
    {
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
}

