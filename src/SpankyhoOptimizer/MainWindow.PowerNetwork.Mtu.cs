using System;
using System.Diagnostics;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void BuildMtuOptimizerPanelCore(StackPanel host, int generation)
    {
        var perf = System.Diagnostics.Stopwatch.StartNew();
        var body = new StackPanel { Spacing = 11 };
        var status = new TextBlock
        {
            Text = "Načítám aktuální MTU…",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        _networkMtuStatus = status;
        var restoreButton = QuickButton("Vrátit původní", () => RestoreOriginalMtuAsync(status));
        restoreButton.Visibility = Visibility.Collapsed;
        status.Tag = restoreButton;
        body.Children.Add(status);
        var packetHost = new Grid { MinHeight = 62 };
        body.Children.Add(packetHost);
        body.Children.Add(new TextBlock
        {
            Text = "MTU mění pouze velikost packetu na aktivním adaptéru. DNS se touto operací nikdy nemění.",
            FontSize = 10.8,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });

        var controlsHost = new StackPanel { Spacing = 8 };
        body.Children.Add(controlsHost);

        body.Children.Add(new TextBlock
        {
            Text = "Automatika otestuje více internetových cílů pomocí DF ping, najde nejvyšší stabilní MTU a před změnou ukáže doporučení. VPN, tunely a virtuální adaptéry se ignorují.",
            Foreground = TextSecondaryBrush(),
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap
        });

        host.Children.Add(BuildSectionSurface("network", "MTU Optimizer", "Aktuální stav • automatická detekce • ověření • obnova", body));
        long shellMs = perf.ElapsedMilliseconds;
        LogService.Info("performance", $"MTU_UI_DEFERRED staged=true shellMs={shellMs}");

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (generation != _navigationGeneration || _section != "network" || !ReferenceEquals(_networkMtuStatus, status) || host.Parent == null || controlsHost.Children.Count > 0)
                return;

            var controlsSw = System.Diagnostics.Stopwatch.StartNew();
            var primary = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            primary.Children.Add(PrimaryQuickButton("Najít nejlepší MTU", () => AutoOptimizeMtuAsync(status)));
            primary.Children.Add(QuickButton("Obnovit stav", () => RefreshMtuStatusAsync(status)));
            primary.Children.Add(restoreButton);
            controlsHost.Children.Add(primary);

            var presets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            presets.Children.Add(new TextBlock { Text = "Rychlé hodnoty:", Foreground = TextSecondaryBrush(), VerticalAlignment = VerticalAlignment.Center });
            foreach (int mtu in new[] { 1500, 1492, 1400 })
            {
                int captured = mtu;
                presets.Children.Add(QuickButton(captured.ToString(), () => ApplyMtuPresetAsync(captured, false, status)));
            }
            controlsHost.Children.Add(presets);

            var custom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            var input = new TextBox { Width = 100, PlaceholderText = "Vlastní MTU", Text = "1500" };
            var ipv6 = new CheckBox { Content = "Také IPv6", VerticalAlignment = VerticalAlignment.Center };
            custom.Children.Add(input);
            custom.Children.Add(ipv6);
            custom.Children.Add(QuickButton("Použít", async () =>
            {
                if (!int.TryParse(input.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                {
                    await ShowMessageAsync("MTU Optimizer", "Zadej platnou číselnou hodnotu MTU.");
                    return;
                }
                await ApplyMtuPresetAsync(value, ipv6.IsChecked == true, status);
            }));
            controlsHost.Children.Add(custom);
            LogService.Info("performance", $"MTU_CONTROLS_DEFERRED ms={controlsSw.ElapsedMilliseconds}");
        });

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (generation != _navigationGeneration || _section != "network" || !ReferenceEquals(_networkMtuStatus, status) || host.Parent == null || packetHost.Children.Count > 0)
                return;
            var graphicSw = System.Diagnostics.Stopwatch.StartNew();
            packetHost.Children.Add(BuildMtuPacketGraphic());
            LogService.Info("performance", $"MTU_PACKET_GRAPHIC_DEFERRED ms={graphicSw.ElapsedMilliseconds}");
        });

        SafeTaskService.Forget(RefreshMtuStatusAsync(status, generation), "network", "MTU status");
    }

    private async Task RefreshMtuStatusAsync(TextBlock status, int generation = -1)
    {
        if (generation < 0) generation = _navigationGeneration;
        if (status.Tag is Button restoreButton) restoreButton.Visibility = Visibility.Collapsed;
        try
        {
            var adapter = await MtuOptimizerService.GetActiveAdapterAsync(_loadCts?.Token ?? _windowLifetimeCts.Token);
            if (_section != "network" || generation != _navigationGeneration ||
                !ReferenceEquals(_networkMtuStatus, status)) return;
            string ipv6Mtu = adapter.Ipv6Mtu > 0 ? adapter.Ipv6Mtu.ToString() : "N/A";
            // "uložen" may only be said about a record the service would really write back:
            // a legacy snapshot without the source marker is refused by RestoreOriginalAsync,
            // so the sentence has to name that state instead of promising a restore.
            bool hasRollback = MtuOptimizerService.HasRollbackSnapshot;
            bool trustedRollback = hasRollback && await MtuOptimizerService.RollbackSnapshotIsTrustedAsync(
                _loadCts?.Token ?? _windowLifetimeCts.Token);
            if (_section != "network" || generation != _navigationGeneration ||
                !ReferenceEquals(_networkMtuStatus, status)) return;
            if (status.Tag is Button verifiedRestoreButton)
                verifiedRestoreButton.Visibility = trustedRollback ? Visibility.Visible : Visibility.Collapsed;
            string rollbackState = !hasRollback ? "zatím neuložen" : trustedRollback
                ? "uložen" : "uložen ze starší verze, obnovení je blokováno";
            status.Text = $"{adapter.Name} • {adapter.Description} • IPv4 MTU {adapter.Ipv4Mtu} • IPv6 MTU {ipv6Mtu}" +
                          (string.IsNullOrWhiteSpace(adapter.Gateway) ? "" : $" • Gateway {adapter.Gateway}") +
                          $" • Původní stav: {rollbackState}";
            status.Foreground = TextSecondaryBrush();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("network", "MTU status read failed", ex);
            status.Text = "MTU nelze načíst: " + ex.Message;
            status.Foreground = WarningBrush();
            ShowActionFeedback("MTU Optimizer", ActionFeedbackKind.Failed, ex.Message);
        }
    }

    private async Task RestoreOriginalMtuAsync(TextBlock status)
    {
        try
        {
            status.Text = "Obnovuji původní MTU a ověřuji výsledek…";
            var after = await MtuOptimizerService.RestoreOriginalAsync(_loadCts?.Token ?? _windowLifetimeCts.Token);
            string ipv6Mtu = after.Ipv6Mtu > 0 ? after.Ipv6Mtu.ToString() : "N/A";
            string detail = $"Původní MTU obnoveno a ověřeno: {after.Name} • IPv4 {after.Ipv4Mtu} • IPv6 {ipv6Mtu}";
            status.Text = detail;
            InvalidateUiDataCache("network-live");
            RefreshNetworkLiveAfterMutation(_loadCts?.Token ?? _windowLifetimeCts.Token);
            ShowActionFeedback("MTU Restore", ActionFeedbackKind.Verified, detail);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("network", "MTU restore failed", ex);
            ShowActionFeedback("MTU Restore", ActionFeedbackKind.Failed, ex.Message);
            await ShowMessageAsync("MTU Optimizer", ex.Message);
            await RefreshMtuStatusAsync(status);
        }
    }

    private async Task AutoOptimizeMtuAsync(TextBlock status)
    {
        try
        {
            status.Text = "Probíhá vícecestný DF path-MTU test (Cloudflare / Google / Quad9)…";
            var result = await MtuOptimizerService.DetectRecommendedAsync(_loadCts?.Token ?? _windowLifetimeCts.Token);
            if (!result.Conclusive)
            {
                status.Text = $"{result.Adapter.Name} • IPv4 MTU {result.CurrentMtu} • {result.Detail}";
                ShowActionFeedback("MTU Auto", ActionFeedbackKind.Unsupported, "DF test nebyl průkazný; MTU zůstalo beze změny.");
                return;
            }

            status.Text = $"{result.Adapter.Name} • Current {result.CurrentMtu} → Recommended {result.RecommendedMtu} • {result.Detail}";
            if (result.RecommendedMtu == result.CurrentMtu)
            {
                ShowActionFeedback("MTU Auto", ActionFeedbackKind.Verified, $"MTU {result.CurrentMtu} je už optimální pro testovanou cestu.");
                return;
            }

            if (!await ShowStyledConfirmAsync(
                "MTU Auto Optimizer",
                $"Adaptér: {result.Adapter.Name}\nAktuální IPv4 MTU: {result.CurrentMtu}\nDoporučené MTU: {result.RecommendedMtu}\nCíl testu: {result.Target}\n\n{result.Detail}",
                "Použít", "Zrušit", "Změna je persistentní a bude ověřena read-backem.")) return;

            await ApplyMtuPresetAsync(result.RecommendedMtu, false, status, skipConfirm: true);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("network", "MTU auto optimize failed", ex);
            ShowActionFeedback("MTU Auto", ActionFeedbackKind.Failed, ex.Message);
            await ShowMessageAsync("MTU Optimizer", ex.Message);
            await RefreshMtuStatusAsync(status);
        }
    }


}
