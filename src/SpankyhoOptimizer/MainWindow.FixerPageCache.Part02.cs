using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private IReadOnlyList<UIElement> GetFixerStaticElements()
    {
        if (_fixerStaticCache != null) return _fixerStaticCache;
        var items = new List<UIElement>();
        // Build the expensive WinUI hero on the existing low-priority UI
        // queue, not during the foreground navigation. The cached placeholder
        // is stable and re-armable after rapid navigation cancellation.
        _fixerHeroHost = new StackPanel();
        items.Add(_fixerHeroHost);
        _fixerStaticActionsHost = new StackPanel { Spacing = 10 };
        items.Add(BuildDashboardExpander(
            "Repair nástroje",
            "Store • síť • GPU • Game Bar • SFC • DISM • Explorer",
            _fixerStaticActionsHost));
        _fixerStaticCache = items;
        return items;
    }

    private void ScheduleDeferredFixerHero(CancellationToken token)
    {
        var host = _fixerHeroHost;
        if (host == null || host.Children.Count > 0 || _fixerHeroQueued) return;
        int generation = _navigationGeneration;
        _fixerHeroQueued = true;
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (generation == _navigationGeneration && ReferenceEquals(_fixerHeroHost, host))
                _fixerHeroQueued = false;
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "fixer" || !ReferenceEquals(_fixerHeroHost, host) ||
                host.Children.Count != 0)
                return;

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            host.Children.Add(BuildModernSectionHero(
                "fixer",
                "Fixer",
                "Kontrola, cílené opravy a ověření výsledku bez slepých zásahů.",
                "SYSTEM HEALTH",
                "Explorer • síť • Store • Update • GPU",
                actions));
        }))
            _fixerHeroQueued = false;
    }

    private void ScheduleDeferredFixerStaticActions(CancellationToken token)
    {
        if (_fixerStaticActionsQueued || _fixerStaticActionsHost == null || _fixerStaticActionsHost.Children.Count >= 7) return;
        _fixerStaticActionsQueued = true;
        // A rapid navigation can interrupt after any of the seven cards.
        // Resume from the existing card count instead of duplicating the first
        // card or leaving the partially populated host permanently incomplete.
        QueueFixerStaticActionBatch(token, _navigationGeneration,
            _fixerStaticActionsHost, _fixerStaticActionsHost.Children.Count);
    }

    private void QueueFixerStaticActionBatch(CancellationToken token, int generation, StackPanel host, int batch)
    {
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "fixer" ||
                !ReferenceEquals(_fixerStaticActionsHost, host))
            {
                // A stale callback must not clear the flag for a newer navigation.
                if (generation == _navigationGeneration && ReferenceEquals(_fixerStaticActionsHost, host))
                    _fixerStaticActionsQueued = false;
                return;
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            BuildFixerStaticActionBatch(host, batch);

            if (batch < 6)
                QueueFixerStaticActionBatch(token, generation, host, batch + 1);
            else
                _fixerStaticActionsQueued = false;
        })) _fixerStaticActionsQueued = false;
    }

    private void BuildFixerStaticActionBatch(StackPanel host, int batch)
    {
        switch (batch)
        {
            case 0:
                host.Children.Add(ActionCard("Microsoft Store", "Vyčistí Store cache přes oficiální WSReset bez odinstalace aplikací.", "Reset Store", ResetStoreCacheAsync));
                break;
            case 1:
                host.Children.Add(ActionCard("Network repair", "Vyčistí DNS cache a resetuje Winsock. Použij při problémech se sítí.", "Opravit síť", RepairNetworkAsync));
                break;
            case 2:
                host.Children.Add(ActionCard("GPU / NVIDIA repair", "Přejde do GPU centra se správou grafického ovladače.", "Otevřít GPU", OpenGpuRepairCenterAsync));
                break;
            case 3:
                host.Children.Add(ActionCard("Game Bar / Capture", "Otevře systémové nastavení Game Baru a záznamu bez slepého přepisování policy.", "Otevřít", OpenGameBarSettingsAsync));
                break;
            case 4:
                host.Children.Add(ActionCard("System File Checker", "Spustí SFC /scannow skrytě. Použij při podezření na poškozené systémové soubory.", "Spustit SFC", async () =>
                {
                    await WindowsActions.RunSfcAsync();
                    InvalidateFixerDynamicCache();
                    await ShowMessageAsync("SFC", "Kontrola systémových souborů byla dokončena.");
                }));
                break;
            case 5:
                host.Children.Add(ActionCard("DISM RestoreHealth", "Opraví Windows component store. Použij při poškození komponent.", "Spustit DISM", async () =>
                {
                    await WindowsActions.RunDismRepairAsync();
                    InvalidateFixerDynamicCache();
                    await ShowMessageAsync("DISM", "RestoreHealth dokončen.");
                }));
                break;
            case 6:
                host.Children.Add(ActionCard("Restart Exploreru", "Rychlá oprava Explorer/UI bez restartu PC.", "Restart Explorer", async () =>
                {
                    await WindowsActions.RestartExplorerAsync();
                    InvalidateFixerDynamicCache();
                }));
                break;
        }
    }

    private async Task ResetStoreCacheAsync()
    {
        ProcessRunner.Open("wsreset.exe");
        ShowActionFeedback("Microsoft Store", ActionFeedbackKind.Info, "WSReset byl spuštěn oficiální cestou Windows. Výsledek ověř Windows Store po dokončení.");
        InvalidateFixerDynamicCache();
        await ShowStyledInfoAsync("Microsoft Store", "Spustil jsem oficiální WSReset. Po dokončení se Store může automaticky otevřít.");
    }

    private async Task RepairNetworkAsync()
    {
        if (!await ShowStyledConfirmAsync("Oprava sítě", "Vyčistí DNS cache a resetuje Winsock. Po resetu Winsock může být potřeba restart Windows.", "Opravit síť", "Zrušit", "Fixer")) return;
        bool completed = await RunCancellableWithProgressAsync(
            "Oprava sítě", "Resetuji DNS/Winsock…",
            token => SystemRepairDiagnosticsService.FlushNetworkAsync(token));
        if (!completed)
        {
            LogService.Info("fixer", "Network repair cancelled by user.");
            return;
        }
        var verify = await SystemRepairDiagnosticsService.VerifyAreaAsync("Network");
        InvalidateFixerDynamicCache();
        if (verify?.Healthy == true)
        {
            ShowActionFeedback("Network repair", ActionFeedbackKind.RestartRequired,
                "DNS/Winsock reset proběhl a síť po opravě odpovídá. Restart dokončí aplikaci Winsock změn.");
            await ShowStyledInfoAsync("Oprava sítě",
                "DNS cache byla vyčištěna a Winsock resetován. Aktuální konektivita byla po opravě ověřena.\n\n" +
                verify.Detail + "\n\nPro plné dokončení restartuj Windows.");
        }
        else
        {
            string detail = verify?.Detail ?? "Post-repair kontrola sítě nebyla dostupná.";
            ShowActionFeedback("Network repair", ActionFeedbackKind.Failed, detail);
            await ShowStyledInfoAsync("Oprava sítě — kontrola",
                "Reset DNS/Winsock proběhl, ale čerstvá kontrola konektivity není zelená.\n\n" + detail +
                "\n\nRestartuj Windows a potom spusť kontrolu znovu.");
        }
    }

    private Task OpenGpuRepairCenterAsync() => ShowSectionAsync("gpu");

    private Task OpenGameBarSettingsAsync()
    {
        ProcessRunner.Open("ms-settings:gaming-gamebar");
        return Task.CompletedTask;
    }
}
