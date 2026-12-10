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
    private int _powerPageRefreshInFlight;
    private async Task BuildPowerPlanAsync(CancellationToken token = default)
    {
        var (snapshotHandled, snapshot, perf, snapshotReadyMs) = await BuildPowerSnapshotPhaseAsync(token);
        if (snapshotHandled) return;
        await BuildPowerSectionsPhaseAsync(token, snapshot, perf, snapshotReadyMs);
    }

    private void BuildPowerLoading(CancellationToken token)
    {
        var loading = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(4, 6, 4, 0)
        };
        loading.Children.Add(new TextBlock
        {
            Text = "Gaming Power Plan",
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        });
        loading.Children.Add(new TextBlock
        {
            Text = "Načítám aktuální plán napájení a ověřené hodnoty…",
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });
        ContentStack.Children.Add(loading);
    }

    private void SchedulePowerSummary(StackPanel host, PowerPlanSnapshot snapshot, StackPanel actions,
        CancellationToken token, int generation)
    {
        if (host.Children.Count > 0) return;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "power" || !ReferenceEquals(host, _powerSummaryHost) ||
                !ContentStack.Children.Contains(host) || host.Children.Count > 0) return;
            host.Children.Add(PowerPlanSummary(snapshot, actions));
        });
    }

    private void SchedulePowerActions(StackPanel host, PowerPlanSnapshot snapshot,
        CancellationToken token, int generation)
    {
        if (host.Children.Count > 0) return;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "power" || !ReferenceEquals(host, _powerActionsHost) ||
                host.Children.Count > 0) return;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            host.Children.Add(PrimaryQuickButton("Použít Recommended", ApplyPerformancePowerAsync));
            if (snapshot.SpankyDuplicateCount > 0)
            {
                host.Children.Add(QuickButton("Vyčistit duplicity", async () =>
                {
                    if (!await ShowStyledConfirmAsync(
                            "Vyčistit duplicitní power plány",
                            $"Odstranit {snapshot.SpankyDuplicateCount} neaktivních duplicit Spankyho Performance? Aktivní plán ani jeho hodnoty se nezmění.",
                            "Vyčistit", "Zrušit"))
                        return;

                    string result = await PerformanceProfilesService.CleanupDuplicatePowerPlansAsync(_windowLifetimeCts.Token);
                    InvalidatePowerPageCache();
                    await ShowStyledInfoAsync("Power Plan", result);
                    await ShowSectionAsync("power");
                }));
            }

            LogService.Info("performance", $"POWER_ACTIONS_DEFERRED ms={sw.ElapsedMilliseconds} buttons={host.Children.Count}");
        });
    }

    private async Task LoadPowerSnapshotAndRefreshAsync(CancellationToken token, int generation)
    {
        try
        {
            // Shared snapshot must survive navigation cancellation; refresh UI only when this load actually published fresh state.
            await PowerPlanStateService.ReadAsync(_windowLifetimeCts.Token);
            if (PowerPlanStateService.TryGetFreshSnapshot() == null || generation != _navigationGeneration || _section != "power") return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!token.IsCancellationRequested && generation == _navigationGeneration && _section == "power")
                    SafeTaskService.Forget(ShowSectionAsync("power"), "power", "Refresh loaded power page");
            });
        }
        catch (Exception ex)
        {
            LogService.Error("power", "Lazy power snapshot failed", ex);
            if (!token.IsCancellationRequested)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "power") return;
                    ContentStack.Children.Clear();
                    var error = new StackPanel { Spacing = 9, Margin = new Thickness(4, 6, 4, 0) };
                    error.Children.Add(new TextBlock
                    {
                        Text = "Power Plan se nepodařilo načíst: " + ex.Message,
                        Foreground = WarningBrush(),
                        TextWrapping = TextWrapping.Wrap
                    });
                    error.Children.Add(QuickButton("Načíst znovu", async () =>
                    {
                        PowerPlanStateService.InvalidateCache();
                        InvalidatePowerPageCache();
                        await ShowSectionAsync("power");
                    }));
                    ContentStack.Children.Add(error);
                    ShowActionFeedback("Power Plan", ActionFeedbackKind.Failed, ex.Message);
                });
            }
        }
        finally { Interlocked.Exchange(ref _powerPageRefreshInFlight, 0); }
    }

}
