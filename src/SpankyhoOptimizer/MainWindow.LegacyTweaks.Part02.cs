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
    private async Task HydrateUsbToolsAsync(StackPanel shellHost, Border loadingSurface, StackPanel loading, CancellationToken token, int generation)
    {
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();

            static async Task<(T Value, long Ms)> TimedAsync<T>(Task<T> task)
            {
                var phase = System.Diagnostics.Stopwatch.StartNew();
                T value = await task.ConfigureAwait(false);
                return (value, phase.ElapsedMilliseconds);
            }

            var ghostTask = TimedAsync(GhostUsbService.GetAsync());
            var powerTask = TimedAsync(UsbHidInventoryService.GetPowerSnapshotAsync(token));
            await Task.WhenAll(ghostTask, powerTask).ConfigureAwait(false);

            token.ThrowIfCancellationRequested();

            var ghostResult = await ghostTask.ConfigureAwait(false);
            var powerResult = await powerTask.ConfigureAwait(false);
            IReadOnlyList<string> ghosts = ghostResult.Value;
            UsbHidPowerSnapshot power = powerResult.Value;
            long dataMs = sw.ElapsedMilliseconds;
            LogService.Info("performance",
                $"USB_HYDRATE_DATA_PHASE ghostMs={ghostResult.Ms} powerMs={powerResult.Ms} totalMs={dataMs}");

            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "usb") return;
                if (!ContentStack.Children.Contains(shellHost) || !shellHost.Children.Contains(loadingSurface)) return;

                var uiSw = System.Diagnostics.Stopwatch.StartNew();
                shellHost.Children.Remove(loadingSurface);

                shellHost.Children.Add(BuildSectionSurface(
                    "usb",
                    "Úspora napájení",
                    "Selective Suspend • úsporné režimy zařízení • ověření stavu",
                    BuildUsbPowerPanel(power)));

                shellHost.Children.Add(BuildSectionSurface(
                    "usb",
                    "Cleaner odpojených zařízení",
                    "Pouze odpojená USB/HID zařízení • čerstvé ověření před každým odebráním",
                    BuildGhostUsbPanel(ghosts)));

                _usbHydratedGhostCount = ghosts.Count;
                _usbHydrationCompleted = true;

                LogService.Info("performance",
                    $"USB_HYDRATE_UI_PHASE totalUiMs={uiSw.ElapsedMilliseconds}");
                LogService.Info("usb",
                    $"USB_PAGE_RENDERED ghosts={ghosts.Count} powerRegistry={power.RegistryDeviceParameters} dataMs={dataMs}");
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("usb", "USB/HID page load failed", ex);
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "usb") return;
                loading.Children.Clear();
                loading.Children.Add(new TextBlock
                {
                    Text = "USB/HID inventory se nepodařilo načíst: " + ex.Message,
                    Foreground = WarningBrush(),
                    TextWrapping = TextWrapping.Wrap
                });
                loading.Children.Add(QuickButton("Zkusit znovu", RefreshUsbSectionAsync));
                ShowActionFeedback("USB / HID", ActionFeedbackKind.Failed, ex.Message);
            });
        }
    }

    internal async Task RunUsbDeferredRenderSmokeAsync()
    {
        UsbHidInventoryService.Invalidate();
        GhostUsbService.InvalidateCache();

        var sw = System.Diagnostics.Stopwatch.StartNew();
        await ShowSectionAsync("usb");
        sw.Stop();
        long renderMs = sw.ElapsedMilliseconds;

        if (renderMs > 100)
            throw new InvalidOperationException($"USB deferred shell render too slow: {renderMs} ms.");

        DateTime deadline = DateTime.UtcNow.AddSeconds(4);
        while (!_usbHydrationCompleted && DateTime.UtcNow < deadline)
            await Task.Delay(25);

        if (!_usbHydrationCompleted)
            throw new InvalidOperationException("USB deferred smoke did not finish hydration.");
        if (_usbHydratedGhostCount < 0)
            throw new InvalidOperationException($"USB deferred smoke returned invalid ghost count: {_usbHydratedGhostCount}.");

        LogService.Info("performance", $"USB_DEFERRED_RENDER_SMOKE_OK renderMs={renderMs} ghosts={_usbHydratedGhostCount} powerAndCleanerOnly=true");
    }

    private StackPanel BuildUsbPowerPanel(UsbHidPowerSnapshot power)
    {
        var stack = new StackPanel { Spacing = 10 };
        string selective = power.SelectiveSuspendDisabled switch
        {
            true => "Selective Suspend: vypnutý",
            false => "Selective Suspend: zapnutý",
            _ => "Selective Suspend: stav nelze přečíst"
        };
        string registry = power.RegistryDeviceParameters == 0
            ? "Úsporné režimy zařízení: žádné dostupné hodnoty"
            : $"Úsporné režimy zařízení: {power.RegistryPowerSavingDisabled}/{power.RegistryDeviceParameters} bez úsporného režimu";

        stack.Children.Add(new TextBlock
        {
            Text = selective,
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = power.SelectiveSuspendDisabled == true ? SuccessBrush() : WarningBrush()
        });
        stack.Children.Add(new TextBlock { Text = registry, FontSize = 11, Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap });

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(PrimaryQuickButton("Vypnout všechny úsporné režimy", DisableUsbPowerSavingEverywhereAsync));
        actions.Children.Add(QuickButton("Zapnout Selective Suspend v plánu", RestoreUsbSelectiveSuspendAsync));
        stack.Children.Add(actions);
        return stack;
    }


}
