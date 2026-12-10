using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using SpankyhoOptimizer.ViewModels;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private IReadOnlyList<TaskInfo>? _taskRowsSnapshot;
    private TaskRowViewModel[]? _taskRowsCache;
    private int _taskPageLoadGeneration;

    private TaskRowViewModel[] GetTaskRows(IReadOnlyList<TaskInfo> tasks)
    {
        if (ReferenceEquals(_taskRowsSnapshot, tasks) && _taskRowsCache != null) return _taskRowsCache;
        var rows = new TaskRowViewModel[tasks.Count];
        for (int i = 0; i < tasks.Count; i++) rows[i] = new TaskRowViewModel(tasks[i], OnTaskRowChanged);
        _taskRowsSnapshot = tasks;
        return _taskRowsCache = rows;
    }

    private static DataTemplate TaskRowTemplate() => UiResourceService.Get<DataTemplate>("TaskRowTemplateV136");

    private Button ComponentRecommendedCtaButton(string text, Func<Task> action)
    {
        var button = QuickButton(text, action);
        button.MinWidth = 220;
        button.MinHeight = 34;
        button.Padding = new Thickness(13, 6, 13, 6);
        button.CornerRadius = new CornerRadius(10);
        // Same primary blue-glass action used across every section.
        ApplyMaterialButtonAppearance(button, primary: true);
        button.BorderThickness = new Thickness(1);
        button.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        button.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 9,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                SidebarIcon("components", 18),
                new TextBlock { Text = text, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = OnAccentTextBrush(), VerticalAlignment = VerticalAlignment.Center }
            }
        };
        return button;
    }

    private Task BuildServiceManagerPageAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int generation = _navigationGeneration;
        // The deferred method does no UI work until its one low-priority
        // dispatcher commit. Avoid queueing the delay itself to the UI thread.
        SafeTaskService.Forget(
            CompleteServiceUiDeferredAsync(token, generation),
            "services",
            "Deferred service UI");
        return Task.CompletedTask;
    }

    private async Task CompleteServiceUiDeferredAsync(CancellationToken token, int generation)
    {
        var firstPaint = System.Diagnostics.Stopwatch.StartNew();
        // One short deferred pass instead of two queued compositions
        // separated by 75+35 ms of unavoidable first-paint waiting.
        await Task.Delay(32, token).ConfigureAwait(false);
        if (token.IsCancellationRequested || generation != _navigationGeneration) return;

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "components" || _sub != "Služby") return;

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            actions.Children.Add(PrimaryQuickButton("Použít doporučené", ApplyWinUtilRecommendedServicesAsync));
            actions.Children.Add(ComponentRecommendedCtaButton("Podle používání", ShowComponentsContextDialogAsync));
            actions.Children.Add(QuickButton("Obnovit stav", async () =>
            {
                // This panel reads four live registry keys directly;
                // no need to invalidate the expensive all-services catalog.
                InvalidateComponentsPageCache("Služby");
                await ShowSectionAsync("components");
            }));

            ContentStack.Children.Add(BuildModernSectionHero(
                "components",
                "Služby",
                "Bezpečné doporučené nastavení služeb s následným ověřením.",
                "SLUŽBY",
                "4 řízené změny • stav se ověřuje proti Windows",
                actions));

            // Compose both surfaces in the same low-priority dispatcher pass.
            // This preserves navigation cancellation and prevents a redundant
            // second layout invalidation 35 ms later.
            var statusHost = new StackPanel { Spacing = 8 };
            statusHost.Children.Add(new TextBlock
            {
                Text = "Načítám skutečný stav služeb…",
                Foreground = TextSecondaryBrush()
            });
            ContentStack.Children.Add(BuildSectionSurface(
                "components",
                "Skutečný stav služeb",
                "CscService • DiagTrack • MapsBroker • StorSvc",
                statusHost));
            SafeTaskService.Forget(
                LoadManagedServiceStatusAsync(statusHost, token, generation),
                "services",
                "Managed service read-back");
            LogService.Info("performance",
                $"SERVICES_FIRST_PAINT heroAndStatusShellMs={firstPaint.Elapsed.TotalMilliseconds:F2} passes=1 delayMs=32");
        });
    }


    private async Task ApplyWinUtilRecommendedServicesAsync()
    {
        await ApplyWinUtilRecommendedServicesAsyncPhase();
    }


    private async Task ApplyTaskRecommendedPresetAsync()
    {
        var tweaks = CatalogService.GetTweaks("components", "Task Scheduler")
            .Where(x => x.Recommended && x.Risk != TweakRisk.Advanced).ToArray();
        int appliedCount = 0;
        int preservedPendingCount = 0;
        var progressResult = await RunCancellableWithProgressAsync(
            "Task Scheduler — Recommended",
            "Zjišťuji stav a aplikuji pouze dosud nezměněné doporučené úlohy…",
            async token =>
            {
                await _engine.DetectAsync(tweaks, token);
                // Native readback preserves user-staged Pending edits.
                // Never override those choices with Recommended, and never
                // re-apply an already-active or unreadable task.
                preservedPendingCount = tweaks.Count(x => x.IsDirty);
                var candidates = tweaks.Where(x =>
                    x.IsLoaded && !x.IsBusy && !x.IsDirty && !x.Current).ToArray();
                appliedCount = candidates.Length;
                if (appliedCount == 0)
                    return Array.Empty<string>();
                foreach (var tweak in candidates) tweak.Pending = true;
                return await _engine.ApplyAsync(candidates, token);
            },
            result => result.Count == 0,
            result => result.Count == 0 ? string.Empty : string.Join(" • ", result.Take(2)));
        await ApplyTaskRecommendedPresetAsyncPhase(tweaks, appliedCount, preservedPendingCount, progressResult);
    }

}
