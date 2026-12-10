using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private volatile bool _usbHydrationCompleted;
    private int _usbHydratedGhostCount = -1;

    private Task BuildUsbToolsAsync(CancellationToken token = default)
    {
        int generation = _navigationGeneration;
        token.ThrowIfCancellationRequested();
        var shellPerf = System.Diagnostics.Stopwatch.StartNew();
        _usbHydrationCompleted = false;
        _usbHydratedGhostCount = -1;

        var shellHost = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Stretch };
        ContentStack.Children.Add(shellHost);

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "usb" || !ContentStack.Children.Contains(shellHost) || shellHost.Children.Count > 0)
                return;

            var deferred = System.Diagnostics.Stopwatch.StartNew();
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            actions.Children.Add(PrimaryQuickButton("Vypnout úsporné režimy", DisableUsbPowerSavingEverywhereAsync));
            actions.Children.Add(QuickButton("Obnovit", RefreshUsbSectionAsync));

            shellHost.Children.Add(BuildModernSectionHero(
                "usb",
                "USB / HID",
                "Správa napájení a bezpečné čištění odpojených zařízení.",
                "USB CLEANER",
                "Selective Suspend • úsporné režimy • odpojená zařízení",
                actions));

            var loading = new StackPanel { Spacing = 8 };
            loading.Children.Add(new ProgressRing { IsActive = true, Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Left });
            loading.Children.Add(new TextBlock { Text = "Načítám stav napájení a odpojená zařízení…", Foreground = TextSecondaryBrush() });
            var loadingSurface = BuildSectionSurface("usb", "USB / HID stav", "Úspora napájení • čištění odpojených zařízení", loading);
            shellHost.Children.Add(loadingSurface);

            LogService.Info("performance", $"USB_SHELL_DEFERRED ms={deferred.ElapsedMilliseconds}");

            SafeTaskService.Forget(
                HydrateUsbToolsAsync(shellHost, loadingSurface, loading, token, generation),
                "usb",
                "Hydrate USB/HID dashboard");
        });

        LogService.Info("performance", $"USB_SHELL_PHASE totalMs={shellPerf.ElapsedMilliseconds} deferredKickoff=true");
        return Task.CompletedTask;
    }


    private async Task DisableUsbPowerSavingEverywhereAsync()
    {
        var progressResult = await RunCancellableWithProgressAsync(
            "USB / HID — Max Performance",
            "Vypínám Selective Suspend a dostupné úsporné režimy jednotlivých zařízení…",
            async token =>
            {
                await WindowsActions.SetUsbSelectiveSuspendAsync(true, token);
                return await UsbPowerMutationService.DisableDevicePowerSavingAsync(token);
            });
        if (!progressResult.Completed)
        {
            LogService.Info("usb", "USB Max Performance cancelled by user.");
            return;
        }
        int changed = progressResult.Result;

        UsbHidInventoryService.Invalidate();
        UsbHidPowerSnapshot verified = await UsbHidInventoryService.GetPowerSnapshotAsync();
        bool planVerified = verified.SelectiveSuspendDisabled == true;
        bool deviceFlagsVerified = verified.RegistryPowerSavingEnabled == 0;
        if (planVerified && deviceFlagsVerified)
        {
            ShowActionFeedback("USB/HID napájení", ActionFeedbackKind.Verified,
                $"Selective Suspend vypnutý; {verified.RegistryPowerSavingDisabled}/{verified.RegistryDeviceParameters} dostupných device flagů potvrzeno jako bez úspory.");
            await ShowStyledInfoAsync("USB/HID napájení",
                $"Ověření je v pořádku. Selective Suspend je vypnutý a {verified.RegistryPowerSavingDisabled}/{verified.RegistryDeviceParameters} dostupných USB/HID instancí má vypnuté úsporné režimy. Změna se plně projeví po znovupřipojení zařízení nebo restartu.");
        }
        else
        {
            string detail = $"Selective Suspend: {(planVerified ? "vypnutý" : "neověřeno")} • zařízení: {verified.RegistryPowerSavingDisabled}/{verified.RegistryDeviceParameters} bez úspory";
            ShowActionFeedback("USB/HID napájení", ActionFeedbackKind.Failed, detail);
            await ShowStyledInfoAsync("USB/HID napájení — ověření",
                "Zápis proběhl, ale Windows nepotvrdil všechny změny. " + detail + ". Zkus restart nebo znovupřipojení zařízení a potom akci spusť znovu.");
        }
        await ShowSectionAsync("usb");
    }
    private StackPanel? _networkToolsRow;
    private Border? _networkToolsCard;
    private bool _networkToolsQueued;
    private int _networkToolsQueuedGeneration = -1;


    private StackPanel? _storageToolsRow;
    private Border? _storageMaintenanceCard;
    private int _storageToolsQueuedGeneration;

    private void BuildStorageTools()
    {
        if (_storageMaintenanceCard != null)
        {
            AttachCachedElement(_storageMaintenanceCard);
            return;
        }
        var row = _storageToolsRow ?? new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(QuickButton("Spustit TRIM všech SSD", async () =>
        {
            await WindowsActions.RetrimAllAsync();
            await ShowMessageAsync("Úložiště", "Optimalizace a TRIM disků byly dokončeny.");
        }));
        row.Children.Add(QuickButton("Zdraví disků", async () => await ShowMessageAsync("Zdraví disků", await StorageMaintenanceService.GetHealthAsync())));
        row.Children.Add(QuickButton("Analyzovat a vyčistit cache", async () =>
        {
            var scanProgress = await RunCancellableWithProgressAsync(
                "Cleaner — analýza",
                "Počítám velikost bezpečných cache…",
                token => StorageMaintenanceService.ScanSafeCleanupAsync(token));
            if (!scanProgress.Completed)
            {
                LogService.Info("storage", "Cleaner scan cancelled by user.");
                return;
            }
            var scan = scanProgress.Result;
            if (scan.TotalBytes <= 0 || scan.Categories.All(x => x.Bytes <= 0))
            {
                ShowActionFeedback("Cleaner", ActionFeedbackKind.Info, "Bezpečné cache jsou už čisté.");
                await ShowMessageAsync("Cleaner", "Nebyly nalezeny žádné bezpečné cache k vyčištění.");
                return;
            }

            var chooser = new StackPanel { Spacing = 8 };
            chooser.Children.Add(new TextBlock
            {
                Text = $"Celkem nalezeno: {scan.TotalBytes / 1048576d:0.0} MB",
                FontSize = 13,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = TextPrimaryBrush()
            });

            var checks = new List<CheckBox>(scan.Categories.Count);
            foreach (var category in scan.Categories)
            {
                var check = new CheckBox
                {
                    Content = $"{category.Name} — {category.Bytes / 1048576d:0.0} MB",
                    IsChecked = category.Bytes > 0,
                    IsEnabled = category.Bytes > 0,
                    Tag = category.Id
                };
                checks.Add(check);
                chooser.Children.Add(check);
            }

            var selectionActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            selectionActions.Children.Add(QuickButton("Vybrat vše", () =>
            {
                foreach (CheckBox check in checks)
                    if (check.IsEnabled) check.IsChecked = true;
                return Task.CompletedTask;
            }));
            selectionActions.Children.Add(QuickButton("Zrušit vše", () =>
            {
                foreach (CheckBox check in checks)
                    if (check.IsEnabled) check.IsChecked = false;
                return Task.CompletedTask;
            }));
            chooser.Children.Add(selectionActions);

            if (!await ShowStyledContentAsync(
                    "Cleaner — vyber kategorie",
                    "Nejdřív se velikost skutečně změří. Mažou se pouze bezpečné dočasné a shader cache.",
                    chooser,
                    "Vyčistit vybrané"))
                return;

            var selectedIds = new List<string>(checks.Count);
            foreach (CheckBox check in checks)
                if (check.IsChecked == true && check.Tag is string id)
                    selectedIds.Add(id);
            string[] selected = selectedIds.ToArray();
            if (selected.Length == 0)
            {
                ShowActionFeedback("Cleaner", ActionFeedbackKind.Info, "Není vybraná žádná kategorie.");
                return;
            }

            var clearProgress = await RunCancellableWithProgressAsync(
                "Cleaner",
                "Mažu vybrané cache a ověřuji skutečně uvolněné místo…",
                token => StorageMaintenanceService.ClearSafeCachesAsync(selected, token));
            if (!clearProgress.Completed)
            {
                LogService.Info("storage", "Cleaner delete cancelled by user.");
                return;
            }
            var result = clearProgress.Result;

            var after = await StorageMaintenanceService.ScanSafeCleanupAsync();
            string detail = $"Uvolněno {result.FreedBytes / 1048576d:0.0} MB • zbývá {after.TotalBytes / 1048576d:0.0} MB";
            if (result.FailedFiles > 0) detail += $" • zamčené/nepřístupné soubory: {result.FailedFiles}";
            ShowActionFeedback(
                "Cleaner",
                result.FailedFiles > 0 ? ActionFeedbackKind.Info : ActionFeedbackKind.Verified,
                detail);
            await ShowMessageAsync("Cleaner", detail);
        }));
        _storageToolsRow = row;
        _storageMaintenanceCard = BuildDashboardExpander(
            "Údržba disků",
            "TRIM • zdraví disků • bezpečné cache",
            row);
        ContentStack.Children.Add(_storageMaintenanceCard);
    }

}
