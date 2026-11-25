using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void BuildWindowsModernizerStartupPanel(CancellationToken token)
    {
        int generation = _navigationGeneration;
        var host = new StackPanel { Spacing = 8 };
        var status = new TextBlock
        {
            Text = "Načítám stav řízeného spuštění…",
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        void RefreshStartupState()
        {
            WindowsModernizerSnapshot current = WindowsModernizerService.ReadSnapshot();
            status.Text = $"Zpoždění Startu={(current.StartupDelayOff ? "0 ms" : "Výchozí")} • Spotify odklad={(current.SpotifyDelayed ? "ON" : "OFF")}";
        }

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(PrimaryQuickButton("Použít řízené spuštění", async () =>
        {
            try
            {
                await WindowsModernizerService.ApplyStartupProfileAsync(_windowLifetimeCts.Token);
                StartupManagerService.InvalidateCache(invalidateTaskScheduler: true);
                RefreshStartupState();
                WindowsModernizerSnapshot verified = WindowsModernizerService.ReadSnapshot();
                if (!verified.StartupDelayOff || !verified.SpotifyDelayed)
                    throw new InvalidOperationException("Ověřený stav řízeného spuštění neodpovídá cíli (StartupDelay/Spotify).");
                ShowActionFeedback("Řízené spuštění", ActionFeedbackKind.Verified, status.Text);
            }
            catch (Exception ex)
            {
                status.Text = ex.Message;
                ShowActionFeedback("Řízené spuštění", ActionFeedbackKind.Failed, ex.Message);
            }
        }));
        actions.Children.Add(QuickButton("Obnovit původní", async () =>
        {
            try
            {
                await WindowsModernizerService.RestoreStartupProfileAsync(_windowLifetimeCts.Token);
                StartupManagerService.InvalidateCache(invalidateTaskScheduler: true);
                RefreshStartupState();
                ShowActionFeedback("Řízené spuštění", ActionFeedbackKind.Verified, status.Text);
            }
            catch (Exception ex)
            {
                status.Text = ex.Message;
                ShowActionFeedback("Řízené spuštění", ActionFeedbackKind.Failed, ex.Message);
            }
        }));
        host.Children.Add(actions);
        host.Children.Add(ActionCard(
            "60s kontrola po přihlášení",
            "Změří po 60 sekund CPU a private RAM procesů a ukáže nejaktivnější položky bez změn systému.",
            "Spustit kontrolu",
            async () =>
            {
                try
                {
                    status.Text = "Probíhá 60s kontrola po přihlášení…";
                    status.Text = await WindowsModernizerService.RunPostLoginAuditAsync(60, _windowLifetimeCts.Token);
                    ShowActionFeedback("Kontrola po přihlášení", ActionFeedbackKind.Info, status.Text);
                }
                catch (Exception ex)
                {
                    status.Text = ex.Message;
                    ShowActionFeedback("Kontrola po přihlášení", ActionFeedbackKind.Failed, ex.Message);
                }
            }));
        host.Children.Add(status);
        ContentStack.Children.Add(BuildSectionSurface(
            "startup",
            "Řízené spuštění",
            "Spotify 35 s • bez zpoždění Startu • vratné změny • kontrola po přihlášení",
            host));

        SafeTaskService.Forget(Task.Run(async () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            WindowsModernizerSnapshot state = await Task.Run(
                WindowsModernizerService.ReadSnapshot,
                token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            LogService.Info("performance", $"STARTUP_MODERNIZER_DEFERRED_READ ms={sw.ElapsedMilliseconds}");
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested ||
                    generation != _navigationGeneration ||
                    _section != "startup" ||
                    host.Parent == null) return;
                status.Text = $"Zpoždění Startu={(state.StartupDelayOff ? "0 ms" : "Výchozí")} • Spotify odklad={(state.SpotifyDelayed ? "ON" : "OFF")}";
            });
        }, token), "startup", "Startup modernizer state");
    }

    private void BuildWindowsModernizerVendorPanel(CancellationToken token)
    {
        int generation = _navigationGeneration;
        var host = new StackPanel { Spacing = 8 };
        var status = new TextBlock
        {
            Text = "Načítám stav služeb výrobců a aktualizátorů…",
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        WindowsModernizerSnapshot RefreshVendorState()
        {
            WindowsModernizerSnapshot current = WindowsModernizerService.ReadSnapshot();
            status.Text = $"Služby výrobců ručně: {current.VendorServicesTuned}/{current.VendorServicesPresent} • Armoury Download Tool={(current.ArmouryDownloadPresent ? (current.ArmouryDownloadDisabled ? "Vypnuto" : "Aktivní / ručně") : "není nainstalovaný")}";
            return current;
        }
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(PrimaryQuickButton("Optimalizovat služby výrobců", async () =>
        {
            try
            {
                await WindowsModernizerService.ApplyVendorIdleAsync(_windowLifetimeCts.Token);
                ServiceCatalogService.InvalidateCache();
                TaskSchedulerService.InvalidateCache();
                WindowsModernizerSnapshot current = RefreshVendorState();
                if (current.VendorServicesTuned != current.VendorServicesPresent ||
                    (current.ArmouryDownloadPresent && !current.ArmouryDownloadDisabled))
                    throw new InvalidOperationException("Ověřený stav služeb výrobců neodpovídá cílovému nastavení.");
                ShowActionFeedback("Služby výrobců", ActionFeedbackKind.Verified, status.Text);
            }
            catch (Exception ex)
            {
                status.Text = ex.Message;
                ShowActionFeedback("Služby výrobců", ActionFeedbackKind.Failed, ex.Message);
            }
        }));
        actions.Children.Add(QuickButton("Obnovit původní", async () =>
        {
            try
            {
                await WindowsModernizerService.RestoreVendorIdleAsync(_windowLifetimeCts.Token);
                ServiceCatalogService.InvalidateCache();
                TaskSchedulerService.InvalidateCache();
                RefreshVendorState();
                ShowActionFeedback("Služby výrobců", ActionFeedbackKind.Verified, status.Text);
            }
            catch (Exception ex)
            {
                status.Text = ex.Message;
                ShowActionFeedback("Služby výrobců", ActionFeedbackKind.Failed, ex.Message);
            }
        }));
        host.Children.Add(actions);
        host.Children.Add(status);
        ContentStack.Children.Add(BuildSectionSurface(
            "components",
            "Služby výrobců / aktualizátory",
            "ASUS • Armoury Crate • Google aktualizátor • neplatná ASUS úloha",
            host));

        SafeTaskService.Forget(Task.Run(() =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            WindowsModernizerSnapshot state = WindowsModernizerService.ReadSnapshot();
            token.ThrowIfCancellationRequested();
            LogService.Info("performance", $"VENDOR_PANEL_DEFERRED_READ ms={sw.ElapsedMilliseconds}");
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested ||
                    generation != _navigationGeneration ||
                    _section != "components" ||
                    host.Parent == null) return;
                status.Text = $"Služby výrobců ručně: {state.VendorServicesTuned}/{state.VendorServicesPresent} • Armoury Download Tool={(state.ArmouryDownloadPresent ? (state.ArmouryDownloadDisabled ? "Vypnuto" : "Aktivní / ručně") : "není nainstalovaný")}";
            });
        }, token), "components", "Stav služeb výrobců");
    }

    private void BuildWindowsModernizerStoragePanel(CancellationToken token)
    {
        int generation = _navigationGeneration;
        var host = new StackPanel { Spacing = 8 };
        var status = new TextBlock
        {
            Text = "Analýza a Retrim běží jen na dostupných pevných discích.",
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        host.Children.Add(actions);
        host.Children.Add(status);
        ContentStack.Children.Add(BuildSectionSurface(
            "storage",
            "Údržba NVMe / SSD",
            "Analýza • Windows Retrim • bez vypínání ochrany zápisové cache",
            host));

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "storage" ||
                host.Parent == null ||
                actions.Children.Count > 0) return;
            var deferred = System.Diagnostics.Stopwatch.StartNew();
            actions.Children.Add(QuickButton("Analyzovat disky", async () =>
            {
                try
                {
                    status.Text = "Analyzuji pevné disky…";
                    status.Text = await WindowsModernizerService.AnalyzeFixedDrivesAsync(_windowLifetimeCts.Token);
                    ShowActionFeedback("Analýza úložiště", ActionFeedbackKind.Info, status.Text);
                }
                catch (Exception ex)
                {
                    status.Text = ex.Message;
                    ShowActionFeedback("Analýza úložiště", ActionFeedbackKind.Failed, ex.Message);
                }
            }));
            actions.Children.Add(PrimaryQuickButton("Retrim SSD/NVMe", async () =>
            {
                if (!await ShowStyledConfirmAsync(
                        "Retrim SSD/NVMe",
                        "Spustit Windows retrim na všech dostupných fixed drives? Nejde o klasickou defragmentaci SSD.",
                        "Retrim", "Zrušit", "Storage"))
                    return;
                try
                {
                    status.Text = "Probíhá retrim…";
                    status.Text = await WindowsModernizerService.RetrimFixedDrivesAsync(_windowLifetimeCts.Token);
                    SystemInsightService.InvalidateStorage(
                        preserveStableDriverMetadata: true,
                        invalidateTemperatures: false,
                        invalidateTrim: true);
                    ShowActionFeedback("Retrim", ActionFeedbackKind.Applied, status.Text);
                }
                catch (Exception ex)
                {
                    status.Text = ex.Message;
                    ShowActionFeedback("Retrim", ActionFeedbackKind.Failed, ex.Message);
                }
            }));
        });
    }

}
