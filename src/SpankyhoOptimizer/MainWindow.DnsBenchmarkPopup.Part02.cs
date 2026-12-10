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
    private async Task RunDnsBenchmarkPopupAsync(CancellationToken navigationToken)
    {
        var catalogStatus = await DnsResolverCatalogService.EnsureFreshAsync(TimeSpan.FromDays(7), navigationToken);

        var state = new DnsBenchmarkPopupState
        {
            PopupCts = CancellationTokenSource.CreateLinkedTokenSource(navigationToken),
            CatalogStatus = catalogStatus
        };
        state.PopupToken = state.PopupCts.Token;
        state.Overlay = CreateDialogOverlay(12600);
        state.NavigationCloseRegistration = navigationToken.Register(() =>
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () => DnsClosePopup(state));
        });

        state.Overlay.Unloaded += (_, _) =>
        {
            // Window shutdown/navigation can unload the overlay without going through DnsClosePopup.
            // Mark it closed so the benchmark finally block owns disposal and no CTS survives
            // after the dialog visual tree is gone.
            state.PopupClosed = true;
            try { state.PopupCts.Cancel(); } catch (ObjectDisposedException) { }
            state.NavigationCloseRegistration.Dispose();
            if (state.BenchmarkFinished)
                state.PopupCts.Dispose();
        };
        state.Card = CreateDialogCard(760, 820, z: 36);
        BuildDnsProgressResults(state);

        state.FinalResults = Array.Empty<DnsBenchmarkResult>();
        state.Filter.SelectionChanged += (_, _) => RenderDnsFinalResults(state);

        BuildDnsApplyPanel(state);

        state.ApplicableResults = Array.Empty<DnsBenchmarkResult>();
        state.ResolverPicker.SelectionChanged += (_, _) => UpdateDnsResolverPreview(state);

        BuildDnsPopupButtons(state);

        var bodyScroll = new ScrollViewer
        {
            Content = state.Root,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollMode = ScrollMode.Auto,
            HorizontalScrollMode = ScrollMode.Disabled
        };

        var layout = new Grid { RowSpacing = 10 };
        layout.RowDefinitions.Add(new RowDefinition());
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.Children.Add(bodyScroll);
        Grid.SetRow(state.Footer, 1);
        layout.Children.Add(state.Footer);

        state.Card.Child = layout;
        var topClose = MountDialog(state.Overlay, state.Card, () => DnsClosePopup(state));
        state.TopClose = topClose;

        bool dnsPopupContractOk =
            state.TopClose != null &&
            state.Actions.Children.Contains(state.CancelButton) &&
            state.ApplyActions.Children.Contains(state.ApplyBestButton) &&
            state.ApplyActions.Children.Contains(state.ApplyFastestButton) &&
            state.ApplyActions.Children.Contains(state.ApplySelectedButton) &&
            state.ApplyActions.Children.Contains(state.RollbackButton) &&
            state.FooterStack.Children.Contains(state.ApplyActions) &&
            state.FooterStack.Children.Contains(state.Actions);

        if (!dnsPopupContractOk)
        {
            LogService.Error("network", "DNS_POPUP_CONTRACT_FAIL", new InvalidOperationException(
                "DNS benchmark popup ztratil povinné Close/Apply/Rollback ovládací prvky."));
            DnsClosePopup(state);
            throw new InvalidOperationException(
                "DNS benchmark popup nemá kompletní ovládání. Otevření bylo z bezpečnostních důvodů zrušeno.");
        }

        LogService.Info("network",
            "DNS_POPUP_CONTRACT_OK sharedClose=true escapeClose=true footerClose=true applyBest=true applyFastest=true applySelected=true rollback=true");

        await RunDnsBenchmarkRunAsync(state);
    }
}
