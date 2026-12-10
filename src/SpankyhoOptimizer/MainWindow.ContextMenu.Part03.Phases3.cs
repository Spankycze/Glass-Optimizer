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

    private Func<Border>[] QueueContextMenuFactoriesPhase(ContextMenuUiState contextState)
    {
        Func<Border>[] contextMenuRowFactories =
        {
            () => ContextMenuToggleRow("Klasické celé kontextové menu", "Vrátí klasické plné menu místo zkráceného Windows 11 menu.", contextState.Classic),
            () => ContextMenuToggleRow("Otevřít Terminal zde", "V hover submenu Terminál a PowerShell.", contextState.Terminal, "HOVER"),
            () => ContextMenuToggleRow("Otevřít CMD zde", "V hover submenu Terminál a PowerShell.", contextState.Cmd, "HOVER"),
            () => ContextMenuToggleRow("Otevřít PowerShell 7 zde", "V hover submenu Terminál a PowerShell.", contextState.PowerShell, "HOVER"),
            () => ContextMenuToggleRow("PowerShell 7 jako správce", "V hover submenu Terminál a PowerShell, se zvýšenými právy.", contextState.AdminPowerShell, "HOVER"),
            () => ContextMenuToggleRow("Terminal jako správce", "V hover submenu Terminál a PowerShell, se zvýšenými právy.", contextState.AdminTerminal, "HOVER"),
            () => ContextMenuToggleRow("Otevřít v Poznámkovém bloku", "Přidá rychlé otevření libovolného souboru v Notepadu.", contextState.Notepad),
            () => ContextMenuToggleRow("Kopírovat úplnou cestu", "Přidá rychlé zkopírování celé cesty k vybranému souboru nebo složce.", contextState.CopyPath),
            () => ContextMenuToggleRow("SHA256 hash", "Vypočítá SHA-256 vybraného souboru přes vestavěný PowerShell příkaz.", contextState.Sha256),
            () => ContextMenuToggleRow("Nový prázdný soubor", "Vytvoří v aktuální složce nový prázdný .txt soubor s bezpečným číslováním názvu.", contextState.NewFile),
            () => ContextMenuToggleRow("Otevřít ve VS Code", "Přidá rychlé otevření aktuální složky ve Visual Studio Code.", contextState.VsCode),
            () => ContextMenuToggleRow("Pokročilé spuštění", "V hover submenu Systémové nástroje.", contextState.AdvancedStartup, "HOVER"),
            () => ContextMenuToggleRow("Restart Explorer", "V hover submenu Systémové nástroje.", contextState.RestartExplorer, "HOVER"),
            () => ContextMenuToggleRow("Správce úloh", "V hover submenu Systémové nástroje.", contextState.TaskManager, "HOVER"),
            () => ContextMenuToggleRow("Správce zařízení", "V hover submenu Systémové nástroje.", contextState.DeviceManager, "HOVER"),
            () => ContextMenuToggleRow("Převzít vlastnictví souboru", "Pokročilá změna vlastníka a oprávnění vybraného souboru.", contextState.Take, "POKROČILÉ")
        };
        return contextMenuRowFactories;
    }

    private void QueueContextMenuRowPhase(Func<Border>[] contextMenuRowFactories, StackPanel essentialToggles, StackPanel toggles, StackPanel maintenance, ContextMenuUiState contextState, long[] maxHolder, int index, bool advancedRequested, bool maintenanceRequested, Action? rejected)
    {
            // A rejected low-priority enqueue must release the caller's pending
            // group flag, otherwise re-expanding the card can never retry.
            bool queued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                // Do not allocate invisible advanced command rows on first
                // navigation. Materialize each group only when first expanded.
                if (index < contextMenuRowFactories.Length)
                {
                    if (index >= 1 && !advancedRequested) return;
                    var target = index < 1 ? essentialToggles : toggles;
                    int targetIndex = index < 1 ? index : index - 1;
                    if (target.Children.Count == targetIndex)
                    {
                        var rowSw = System.Diagnostics.Stopwatch.StartNew();
                        target.Children.Add(contextMenuRowFactories[index]());
                        maxHolder[0] = Math.Max(maxHolder[0], rowSw.ElapsedMilliseconds);
                        if (rowSw.ElapsedMilliseconds >= 8)
                            LogService.Info("performance", $"CONTEXT_MENU_ROW_DEFERRED index={index} ms={rowSw.ElapsedMilliseconds}");
                    }
            QueueContextMenuRowPhase(contextMenuRowFactories, essentialToggles, toggles, maintenance, contextState, maxHolder, index + 1, advancedRequested, false, rejected);
                    return;
                }

                if (maintenanceRequested && maintenance.Children.Count == 0)
                {
                    var maintenanceSw = System.Diagnostics.Stopwatch.StartNew();
                    maintenance.Children.Add(ActionCard("Vyčistit a optimalizovat", "Zapne klasické plné menu hned na první klik, průhlednost a dvě hover submenu bez duplicit.", "Optimalizovat", async () =>
                    {
                        try
                        {
                            ContextMenuService.OptimizeContextMenuExperience();
                            RefreshContextMenuUiStateIfStale(contextState, force: true);
                            await WindowsActions.RestartExplorerAsync();
                            await ShowMessageAsync("Kontextové menu", "Hotovo: plné menu • transparency ON • hover Power nástroje • hover Systémové nástroje.");
                        }
                        catch (Exception ex) { await ShowMessageAsync("Kontextové menu", ex.Message); }
                    }));
                    maintenance.Children.Add(ActionCard("Rozšíření kontextového menu", "Zobrazí nalezená rozšíření pro soubory, složky a pozadí složky. Jednotlivé položky lze bezpečně zapnout nebo vypnout.", "Spravovat", ShowContextHandlersAsync));
                    maintenance.Children.Add(ActionCard("Ověřit stav", "Načte skutečný stav všech položek a znovu synchronizuje přepínače.", "Ověřit", async () =>
                    {
                        try
                        {
                            RefreshContextMenuUiStateIfStale(contextState, force: true);
                            var states = ContextMenuService.ReadOurEntryStates();
                            int enabled = states.Count(x => x.Value);
                            await ShowMessageAsync("Kontextové menu", $"Ověřeno: {enabled}/{states.Count} vlastních položek je zapnutých.");
                        }
                        catch (Exception ex) { await ShowMessageAsync("Context Menu", ex.Message); }
                    }));
                    maintenance.Children.Add(ActionCard("Restartovat Explorer", "Restartuje explorer.exe, aby se změny kontextového menu projevily okamžitě.", "Restartovat", async () =>
                    {
                        try { await WindowsActions.RestartExplorerAsync(); RefreshContextMenuUiStateIfStale(contextState, force: true); await ShowMessageAsync("Context Menu", "Explorer byl restartován a stav znovu načten."); }
                        catch (Exception ex) { await ShowMessageAsync("Context Menu", ex.Message); }
                    }));
                    maintenance.Children.Add(ActionCard("Obnovit naše položky", "Odstraní jen položky vytvořené Spankyho Optimizerem a vrátí nové Windows 11 menu.", "Obnovit", async () =>
                    {
                        try { ContextMenuService.RestoreOurEntries(); RefreshContextMenuUiStateIfStale(contextState, force: true); await WindowsActions.RestartExplorerAsync(); await ShowMessageAsync("Context Menu", "Vlastní položky Optimizeru byly odstraněny."); }
                        catch (Exception ex) { await ShowMessageAsync("Context Menu", ex.Message); }
                    }));
                    LogService.Info("performance", $"CONTEXT_MENU_ROWS_DEFERRED rows={essentialToggles.Children.Count + toggles.Children.Count} maintenance={maintenance.Children.Count} maxRowMs={maxHolder[0]} maintenanceMs={maintenanceSw.ElapsedMilliseconds}");
                }
            });
            if (!queued) rejected?.Invoke();
    }
}

