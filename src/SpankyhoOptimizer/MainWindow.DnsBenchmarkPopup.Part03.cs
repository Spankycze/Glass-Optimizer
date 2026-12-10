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
    private async Task ApplyBenchmarkDnsAsync(
        DnsBenchmarkResult selected,
        IReadOnlyList<DnsBenchmarkResult> pool,
        TextBlock status,
        TextBlock summary,
        Button? rollbackButton,
        Button? sourceButton,
        Border appliedState,
        TextBlock appliedStateTitle,
        TextBlock appliedStateDetails,
        TextBlock applyPreviewText,
        CancellationToken token)
    {
        object? originalButtonContent = sourceButton?.Content;
        if (Interlocked.Exchange(ref _dnsApplyBusy, 1) != 0)
        {
            status.Text = "DNS změna už probíhá…";
            return;
        }
        try
        {
            var (applyHandled, applyResult) = await ApplyBenchmarkDnsPhaseAAsync(selected, pool, status, appliedState, appliedStateTitle, appliedStateDetails, sourceButton, applyPreviewText, token, originalButtonContent);
            if (applyHandled) return;
            await ApplyBenchmarkDnsPhaseBAsync(selected, token, rollbackButton, status, summary, appliedState, appliedStateTitle, appliedStateDetails, sourceButton, applyResult);
        }
        catch (OperationCanceledException)
        {
            if (!token.IsCancellationRequested)
            {
                status.Text = "DNS změna byla zrušena.";
                appliedStateTitle.Text = "DNS změna byla zrušena";
                appliedStateDetails.Text = "Operace byla přerušena. Zkontroluj aktuální DNS; předchozí nastavení lze obnovit ze zálohy, pokud je dostupná.";
                if (sourceButton != null) sourceButton.Content = originalButtonContent;
            }
        }
        catch (Exception ex)
        {
            LogService.Error("network", "DNS benchmark apply failed", ex);
            if (!token.IsCancellationRequested)
            {
                status.Text = "Aplikace DNS selhala.";
                summary.Text = ex.Message;
                appliedState.Visibility = Visibility.Visible;
                appliedState.BorderBrush = WarningBrush();
                appliedStateTitle.Foreground = WarningBrush();
                appliedStateTitle.Text = "DNS změna selhala";
                appliedStateDetails.Text = ex.Message;
                if (sourceButton != null) sourceButton.Content = originalButtonContent;
                ShowActionFeedback("DNS benchmark", ActionFeedbackKind.Failed, ex.Message);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _dnsApplyBusy, 0);
            if (!token.IsCancellationRequested)
            {
                if (rollbackButton != null)
                    rollbackButton.Visibility = DnsProfileService.HasRollbackSnapshot ? Visibility.Visible : Visibility.Collapsed;
                RefreshNetworkDnsDashboardStatus();
                if (sourceButton != null) sourceButton.IsEnabled = true;
            }
        }
    }

    private async Task UpdateDnsCatalogAsync(TextBlock statusText, CancellationToken token)
    {
        try
        {
            var progressResult = await RunCancellableWithProgressAsync(
                "Aktualizuji DNS katalog",
                "Stahuji aktuální resolver list z DNS-Hop…",
                async progressToken =>
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, progressToken);
                    return await DnsResolverCatalogService.UpdateAsync(linked.Token);
                });
            if (!progressResult.Completed)
            {
                LogService.Info("network", "DNS catalog update cancelled by user/navigation.");
                return;
            }
            var result = progressResult.Result;
            if (token.IsCancellationRequested) return;
            DnsBenchmarkService.InvalidateCache();

            statusText.Text = $"DNS-Hop katalog aktualizován: {result.Count} endpointů • UDP/TCP {result.UdpTcp} • DoH {result.Doh} • DoT {result.Dot} • DoQ {result.Doq}.";
            ShowActionFeedback("DNS katalog", ActionFeedbackKind.Verified, $"Aktualizováno {result.Count} endpointů.");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("network", "DNS catalog update failed", ex);
            if (!token.IsCancellationRequested)
            {
                statusText.Text = "Aktualizace DNS katalogu selhala: " + ex.Message;
                ShowActionFeedback("DNS katalog", ActionFeedbackKind.Failed, ex.Message);
            }
        }
    }

    private static string PhaseLabel(string phase) => phase switch
    {
        "preflight" => "rychlý předvýběr všech resolverů",
        "cached" => "cached latency",
        "uncached" => "uncached latency",
        "dotcom" => ".com NS",
        "dnssec-broken" => "DNSSEC broken-signature",
        "dnssec-control" => "DNSSEC control",
        "hijack" => "NXDOMAIN / hijack",
        "done" => "resolver hotov",
        _ => "připravuji"
    };
}
