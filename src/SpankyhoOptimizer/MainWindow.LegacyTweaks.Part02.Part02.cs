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
    private StackPanel BuildGhostUsbPanel(IReadOnlyList<string> ids)
    {
        var stack = new StackPanel { Spacing = 7 };

        if (ids.Count == 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "Žádná odpojená USB/HID zařízení nebyla nalezena.",
                Foreground = SuccessBrush()
            });
            return stack;
        }

        foreach (string id in ids)
        {
            stack.Children.Add(new Border
            {
                Background = SectionCardBackgroundBrush(),
                BorderBrush = SectionBorderBrush(),
                BorderThickness = new Thickness(_darkTheme ? 1.1 : 1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 7, 10, 7),
                Child = new TextBlock
                {
                    Text = id,
                    FontSize = 11.5,
                    Foreground = TextPrimaryBrush(),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        stack.Children.Add(PrimaryQuickButton("Clean", async () =>
        {
            if (!await ShowStyledConfirmAsync(
                    "Vyčistit odpojená USB/HID zařízení?",
                    $"Bude bezpečně znovu ověřeno a odebráno až {ids.Count} odpojených položek. Připojené zařízení se neodebere.",
                    "Clean", "Zrušit", "USB / HID"))
                return;

            int removed = 0;
            int skipped = 0;
            foreach (string id in ids)
            {
                try
                {
                    await GhostUsbService.RemoveAsync(id);
                    removed++;
                }
                catch (InvalidOperationException ex) when (ex.Message.Contains("už není odpojené", StringComparison.OrdinalIgnoreCase))
                {
                    skipped++;
                }
            }

            ShowActionFeedback("USB Cleaner", ActionFeedbackKind.Verified,
                $"Odebráno {removed} odpojených položek" + (skipped > 0 ? $" • {skipped} mezitím připojeno a přeskočeno" : string.Empty) + ".");
            await RefreshUsbSectionAsync();
        }));

        return stack;
    }

    private async Task RefreshUsbSectionAsync()
    {
        UsbHidInventoryService.Invalidate();
        GhostUsbService.InvalidateCache();
        DriverInventoryService.Invalidate();
        await ShowSectionAsync("usb");
    }

    private async Task RestoreUsbSelectiveSuspendAsync()
    {
        var progressResult = await RunCancellableWithProgressAsync(
            "USB / HID — Selective Suspend",
            "Obnovuji Selective Suspend v aktivním plánu napájení…",
            async token =>
            {
                await WindowsActions.SetUsbSelectiveSuspendAsync(false, token);
                return true;
            });
        if (!progressResult.Completed)
        {
            LogService.Info("usb", "Restore USB Selective Suspend cancelled by user.");
            return;
        }

        UsbHidInventoryService.Invalidate();
        UsbHidPowerSnapshot verified = await UsbHidInventoryService.GetPowerSnapshotAsync();
        if (verified.SelectiveSuspendDisabled == false)
            ShowActionFeedback("USB/HID napájení", ActionFeedbackKind.Verified, "Selective Suspend je v aktivním plánu napájení zapnutý a ověření to potvrdilo.");
        else
            ShowActionFeedback("USB/HID napájení", ActionFeedbackKind.Failed, "Windows po zápisu nepotvrdil zapnutý Selective Suspend.");
        await ShowSectionAsync("usb");
    }

    private void ScheduleNetworkTools(CancellationToken token)
    {
        if (_networkToolsCard != null)
        {
            if (!ContentStack.Children.Contains(_networkToolsCard))
                AttachCachedElement(_networkToolsCard);
            return;
        }
        int generation = _navigationGeneration;
        if (_networkToolsQueued && _networkToolsQueuedGeneration == generation) return;
        _networkToolsQueued = true;
        _networkToolsQueuedGeneration = generation;
        bool accepted = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (generation != _navigationGeneration ||
                _networkToolsQueuedGeneration != generation) return;
            _networkToolsQueued = false;
            _networkToolsQueuedGeneration = -1;
            if (token.IsCancellationRequested || _section != "network" ||
                _networkToolsCard != null) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            BuildNetworkTools();
        });
        if (!accepted && _networkToolsQueuedGeneration == generation)
        {
            _networkToolsQueued = false;
            _networkToolsQueuedGeneration = -1;
        }
    }

    private void BuildNetworkTools()
    {
        if (_networkToolsCard != null)
        {
            AttachCachedElement(_networkToolsCard);
            return;
        }

        var row = _networkToolsRow ?? new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(QuickButton("Vyprázdnit DNS cache", async () =>
        {
            await WindowsActions.FlushDnsAsync();
            await ShowMessageAsync("Síť", "DNS cache byla vyprázdněna.");
        }));
        row.Children.Add(QuickButton("Reset Winsock", async () =>
        {
            if (!await ShowStyledConfirmAsync("Resetovat Winsock?", "Opraví poškozené síťové nastavení. Pro dokončení bude potřeba restart Windows.", "Resetovat", "Zrušit", "Internet / Síť")) return;
            await WindowsActions.ResetWinsockAsync();
            await ShowMessageAsync("Síť", "Winsock byl resetován. Restartuj Windows.");
        }));
        row.Children.Add(QuickButton("Síťové adaptéry", () => { ProcessRunner.Open("ncpa.cpl"); return Task.CompletedTask; }));
        _networkToolsRow = row;
        _networkToolsCard = BuildSectionSurface(
            "network",
            "Rychlé opravy",
            "DNS cache • Winsock • systémové adaptéry",
            row);
        ContentStack.Children.Add(_networkToolsCard);
    }

    private void ScheduleStorageTools(CancellationToken token)
    {
        if (_storageMaintenanceCard != null)
        {
            if (!ContentStack.Children.Contains(_storageMaintenanceCard))
                AttachCachedElement(_storageMaintenanceCard);
            return;
        }
        int generation = _navigationGeneration;
        if (_storageToolsQueuedGeneration == generation) return;
        _storageToolsQueuedGeneration = generation;
        void ReleaseQueueTicket()
        {
            if (_storageToolsQueuedGeneration == generation)
                _storageToolsQueuedGeneration = 0;
        }
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            ReleaseQueueTicket();
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "storage" || _storageMaintenanceCard != null) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            BuildStorageTools();
            if (_storagePageCache != null && _storageMaintenanceCard != null &&
                !_storagePageCache.Contains(_storageMaintenanceCard))
                _storagePageCache.Add(_storageMaintenanceCard);
            SchedulePageScrollPolicyRefresh();
        }))
            ReleaseQueueTicket();
    }
}
