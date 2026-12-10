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

    private void BuildWindowsModernizerVendorPanelPhase(CancellationToken token)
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
}

