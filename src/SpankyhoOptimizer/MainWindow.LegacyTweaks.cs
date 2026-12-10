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
        if (BuildStorageToolsCachePhase()) return;
        var row = _storageToolsRow ?? new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(QuickButton("Spustit TRIM všech SSD", async () =>
        {
            await WindowsActions.RetrimAllAsync();
            await ShowMessageAsync("Úložiště", "Optimalizace a TRIM disků byly dokončeny.");
        }));
        row.Children.Add(QuickButton("Zdraví disků", async () => await ShowMessageAsync("Zdraví disků", await StorageMaintenanceService.GetHealthAsync())));
        row.Children.Add(QuickButton("Analyzovat a vyčistit cache", async () =>
        {
            await BuildStorageCleanerActionAsync();
        }));
        _storageToolsRow = row;
        _storageMaintenanceCard = BuildDashboardExpander(
            "Údržba disků",
            "TRIM • zdraví disků • bezpečné cache",
            row);
        ContentStack.Children.Add(_storageMaintenanceCard);
    }

}
