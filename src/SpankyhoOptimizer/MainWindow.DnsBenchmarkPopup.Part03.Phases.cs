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

    private async Task<(bool Handled, DnsApplyResult ApplyResult)> ApplyBenchmarkDnsPhaseAAsync(
        DnsBenchmarkResult selected, IReadOnlyList<DnsBenchmarkResult> pool, TextBlock status,
        Border appliedState, TextBlock appliedStateTitle, TextBlock appliedStateDetails,
        Button? sourceButton, TextBlock applyPreviewText, CancellationToken token, object? originalButtonContent)
    {
        var plan = BuildDnsApplyPlan(selected, pool);
        if (plan.IPv4.Length == 0 && plan.IPv6.Length == 0)
            throw new InvalidOperationException("Vybraný resolver nemá použitelnou IP adresu pro systémové DNS.");

        applyPreviewText.Text = $"Bude nastaveno → Primární: {plan.Primary} • Sekundární: {plan.Secondary}" +
                                (plan.IPv6.Length > 0 ? $" • IPv6: {string.Join(", ", plan.IPv6)}" : string.Empty);

        appliedState.Visibility = Visibility.Visible;
        appliedState.BorderBrush = AccentBrush();
        appliedStateTitle.Foreground = AccentBrush();
        appliedStateTitle.Text = $"Nastavuji DNS: {selected.Name}";
        appliedStateDetails.Text = $"Primární: {plan.Primary} • Sekundární: {plan.Secondary} • probíhá změna a ověření…";

        if (sourceButton != null)
        {
            sourceButton.IsEnabled = false;
            sourceButton.Content = "Nastavuji…";
        }

        applyPreviewText.Text =
            $"Nastavuji → Primární DNS: {plan.Primary} • Sekundární DNS: {plan.Secondary}" +
            (plan.IPv6.Length > 0 ? $" • IPv6: {string.Join(", ", plan.IPv6)}" : string.Empty);
        await Task.Yield();

        var progressResult = await RunCancellableWithProgressAsync(
            "Používám DNS",
            $"Nastavuji {selected.Name} • Primární {plan.Primary} • Sekundární {plan.Secondary}…",
            async progressToken =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, progressToken);
                return await DnsProfileService.ApplyServersAsync(plan.IPv4, plan.IPv6, linked.Token);
            });
        if (!progressResult.Completed)
        {
            LogService.Info("network", $"DNS apply cancelled: {selected.Name}");
            if (!token.IsCancellationRequested)
            {
                status.Text = "DNS změna byla zrušena.";
                appliedState.BorderBrush = WarningBrush();
                appliedStateTitle.Foreground = WarningBrush();
                appliedStateTitle.Text = "DNS změna byla zrušena";
                appliedStateDetails.Text = "Operace byla přerušena. Zkontroluj aktuální DNS; předchozí nastavení lze obnovit ze zálohy, pokud je dostupná.";
                if (sourceButton != null) sourceButton.Content = originalButtonContent;
            }
                return (true, default!);
        }
        var applyResult = progressResult.Result;
            if (token.IsCancellationRequested) return (true, applyResult);
        return (false, applyResult);
    }

    private async Task ApplyBenchmarkDnsPhaseBAsync(
        DnsBenchmarkResult selected, CancellationToken token, Button? rollbackButton,
        TextBlock status, TextBlock summary, Border appliedState, TextBlock appliedStateTitle,
        TextBlock appliedStateDetails, Button? sourceButton, DnsApplyResult applyResult)
    {
        if (rollbackButton != null) rollbackButton.Visibility = Visibility.Visible;
        RefreshNetworkDnsDashboardStatus();

        status.Text = $"DNS změněno: {selected.Name} • ověřuji výkon…";
        appliedState.BorderBrush = SuccessBrush();
        appliedStateTitle.Foreground = SuccessBrush();
        appliedStateTitle.Text = "DNS změněno a ověřeno ✓";
        appliedStateDetails.Text =
            $"Poskytovatel: {selected.Name} • Primární: {applyResult.Primary} • Sekundární: {applyResult.Secondary}" +
            (applyResult.IPv6.Length > 0 ? $" • IPv6: {string.Join(", ", applyResult.IPv6)}" : string.Empty) +
            $" • Ověřeno {DateTime.Now:HH:mm:ss}" +
            (applyResult.VerifiedAdapters.Length > 0 ? $" • Adaptéry: {string.Join(" | ", applyResult.VerifiedAdapters)}" : string.Empty);

        var retest = await DnsBenchmarkService.RetestUdpAsync(selected.Name, selected.Address, token);
        status.Text = retest.IsAlive
            ? $"DNS nastaveno a ověřeno: {selected.Name}"
            : $"DNS nastaveno, ale kontrolní test neodpověděl: {selected.Name}";

        if (retest.IsAlive)
        {
            appliedStateDetails.Text +=
                $" • Kontrolní test {retest.AverageMs:0.0} ms • jitter {retest.JitterMs:0.0} ms • DNSSEC {(retest.SupportsDnssec ? "ANO" : "NE")}";
            summary.Text =
                $"Použito ✓  Primární: {applyResult.Primary} • Sekundární: {applyResult.Secondary} • " +
                $"kontrolní test {retest.AverageMs:0.0} ms • {retest.HealthStatus}";
            if (sourceButton != null) sourceButton.Content = "Použito ✓";
        }
        else
        {
            appliedState.BorderBrush = WarningBrush();
            appliedStateTitle.Foreground = WarningBrush();
            appliedStateTitle.Text = "DNS změněno, kontrolní test bez odpovědi";
            appliedStateDetails.Text += " • Nastavení DNS bylo ověřeno, ale kontrolní DNS dotazy neodpověděly.";
            summary.Text =
                $"DNS bylo změněno na Primární {applyResult.Primary} • Sekundární {applyResult.Secondary}, " +
                "ale kontrolní test neodpověděl. Můžeš použít Vrátit předchozí DNS.";
            if (sourceButton != null) sourceButton.Content = "Použito • bez kontrolního testu";
        }

        ShowActionFeedback("DNS benchmark", retest.IsAlive ? ActionFeedbackKind.Verified : ActionFeedbackKind.Failed,
            retest.IsAlive
                ? $"Primární {applyResult.Primary} • Sekundární {applyResult.Secondary} • kontrolní test {retest.AverageMs:0.0} ms"
                : $"Primární {applyResult.Primary} • Sekundární {applyResult.Secondary} • kontrolní test selhal");
    }
}

