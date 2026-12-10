using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private Task BuildStorageHealthAsync(CancellationToken token)
    {
        var body = new StackPanel { Spacing = 8 };
        _storageHealthBody = body;
        body.Children.Add(new TextBlock { Text = "Načítám stav NVMe / SSD…", Foreground = TextSecondaryBrush() });
        ContentStack.Children.Add(BuildSectionSurface("storage", "NVMe / SSD health", "Stav disků bez zbytečných systémových zásahů", body));
        SafeTaskService.Forget(LoadStorageHealthAsync(body, token), "storage", "Lazy storage health");
        return Task.CompletedTask;
    }

    private async Task LoadStorageHealthAsync(StackPanel body, CancellationToken token)
    {
        int generation = _navigationGeneration;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Task<IReadOnlyList<StorageDeviceInsight>> diskTask = SystemInsightService.GetStorageAsync(token);
        try
        {
            if (!diskTask.IsCompleted)
            {
                LogService.Info("performance", $"STORAGE_HEALTH_UI_FALLBACK waitMs={sw.ElapsedMilliseconds} immediate=true");
                RenderStorageHealth(body, Array.Empty<StorageDeviceInsight>(), BuildFastStorageFallback(), generation);
                SafeTaskService.Forget(CompleteStorageHealthAsync(diskTask, body, generation, token), "storage", "Deferred storage health details");
                return;
            }

            LogService.Info("performance", $"STORAGE_HEALTH_UI_READY waitMs={sw.ElapsedMilliseconds} cached=true");
            RenderStorageHealth(body, await diskTask.ConfigureAwait(false), null, generation);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("Storage insight failed", ex);
            if (!token.IsCancellationRequested && generation == _navigationGeneration && _section == "storage" && ReferenceEquals(_storageHealthBody, body))
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "storage" || !ReferenceEquals(_storageHealthBody, body) || body.Parent == null) return;
                    body.Children.Clear();
                    body.Children.Add(new TextBlock
                    {
                        Text = "Stav NVMe / SSD se nepodařilo načíst: " + ex.Message,
                        Foreground = WarningBrush(),
                        TextWrapping = TextWrapping.Wrap
                    });
                    body.Children.Add(QuickButton("Načíst znovu", () =>
                        LoadStorageHealthAsync(body, token)));
                    ShowActionFeedback("NVMe / SSD health", ActionFeedbackKind.Failed, ex.Message);
                });
            }
        }
    }

    private async Task CompleteStorageHealthAsync(
        Task<IReadOnlyList<StorageDeviceInsight>> diskTask,
        StackPanel body,
        int generation,
        CancellationToken token)
    {
        try
        {
            var disks = await diskTask.ConfigureAwait(false);
            if (!token.IsCancellationRequested &&
                generation == _navigationGeneration &&
                _section == "storage" &&
                ReferenceEquals(_storageHealthBody, body))
                RenderStorageHealth(body, disks, null, generation);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogService.Error("Deferred storage insight failed", ex);
            if (!token.IsCancellationRequested && generation == _navigationGeneration && _section == "storage" && ReferenceEquals(_storageHealthBody, body))
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "storage" || !ReferenceEquals(_storageHealthBody, body) || body.Parent == null) return;
                    body.Children.Clear();
                    body.Children.Add(new TextBlock
                    {
                        Text = "Detailní stav disků se nepodařilo dokončit: " + ex.Message,
                        Foreground = WarningBrush(),
                        TextWrapping = TextWrapping.Wrap
                    });
                    body.Children.Add(QuickButton("Načíst znovu", () =>
                        LoadStorageHealthAsync(body, token)));
                });
            }
        }
    }

    private static string BuildFastStorageFallback() =>
        "Detailní stav disků se načítá na pozadí.";

    private void RenderStorageHealth(
        StackPanel body,
        IReadOnlyList<StorageDeviceInsight> disks,
        string? fallback,
        int generation)
    {
        if (generation != _navigationGeneration ||
            _section != "storage" ||
            !ReferenceEquals(_storageHealthBody, body)) return;
        RenderStorageHealthPhase(body, disks, fallback, generation);
    }

    private async Task BuildHardwareRecommendedPanelAsync(string section, IReadOnlyList<TweakDefinition> tweaks, CancellationToken token)
    {
        if (section is not ("memory" or "gpu" or "network" or "storage")) return;
        if (section == "memory" && _memoryRecommendedPanel != null && DateTime.UtcNow - _memoryRecommendedAt < TimeSpan.FromSeconds(20))
        {
            ContentStack.Children.Add(_memoryRecommendedPanel);
            return;
        }
        var plan = await RecommendedEngine.BuildAsync(tweaks, token);
        if (token.IsCancellationRequested || _section != section) return;
        var map = tweaks.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        int eligible = plan.Decisions.Count(x => x.Eligible && x.Enable);
        int active = plan.Decisions.Count(x => x.Eligible && x.Enable && map.TryGetValue(x.TweakId, out var t) && t.Current);
        int pending = plan.Decisions.Count(x => x.Eligible && x.Enable && map.TryGetValue(x.TweakId, out var t) && !t.Current);
        int skipped = plan.Decisions.Count(x => !x.Eligible && x.Tier is "Protected" or "AutoProtected" or "Blocked");
        var body = new StackPanel { Spacing = 7 };
        body.Children.Add(new TextBlock { Text = $"DOPORUČENO {eligible}   •   UŽ SPRÁVNĚ {active}   •   K APLIKACI {pending}   •   PŘESKOČENO {skipped}", FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap });
        foreach (var d in plan.Decisions.Where(x => x.Eligible || x.Tier is "Protected" or "AutoProtected").Take(8))
        {
            string name = map.TryGetValue(d.TweakId, out var t) ? t.Name : d.TweakId;
            body.Children.Add(new TextBlock { Text = $"{(d.Eligible ? "✓" : "—")} {name} — {d.Reason}", FontSize = 10.5, Foreground = d.Eligible ? TextSecondaryBrush() : UiBrush("SpankyWarningBrush"), TextWrapping = TextWrapping.Wrap });
        }
        if (section == "memory")
            body.Children.Add(QuickButton("RAM / ReBAR – zkontrolovat", ShowFirmwareReadinessAsync));
        var panel = BuildSectionSurface(section, "Doporučení podle hardwaru", plan.HardwareSummary, body);
        if (section == "memory")
        {
            _memoryRecommendedPanel = panel;
            _memoryRecommendedAt = DateTime.UtcNow;
        }
        ContentStack.Children.Add(panel);
    }

    private FrameworkElement InsightRow(string label, string value)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(new TextBlock { Text = label, FontSize = 10.5, CharacterSpacing = 80, Foreground = TextSecondaryBrush(), FontWeight = FontWeights.SemiBold });
        var text = new TextBlock { Text = value, FontSize = 11.5, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(text, 1); row.Children.Add(text); return row;
    }
}