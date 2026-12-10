using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private Task BuildSpicetifyPageAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (TryAttachSpicetifyPageCache(token)) return Task.CompletedTask;

        var perf = System.Diagnostics.Stopwatch.StartNew();
        var heroActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        heroActions.Children.Add(QuickButton("Obnovit", () => { InvalidateSpicetifyPageCache(); return ShowSectionAsync("spicetify"); }));
        var configButton = QuickButton("Otevřít config", () => { SpicetifyService.OpenConfigRoot(); return Task.CompletedTask; });
        configButton.IsEnabled = false;
        heroActions.Children.Add(configButton);

        ContentStack.Children.Add(BuildModernSectionHero(
            "spicetify",
            "Spotify / Spicetify",
            "Spotify, Spicetify, Marketplace a vzhled v jednom dashboardu.",
            "SPOTIFY MOD",
            "Načítám Spotify • Spicetify • Marketplace…",
            heroActions));
        var host = new StackPanel { Spacing = 10 };
        host.Children.Add(new TextBlock { Text = "Načítám stav…", Foreground = TextSecondaryBrush() });
        ContentStack.Children.Add(host);
        long shellMs = perf.ElapsedMilliseconds;
        LogService.Info("performance", $"SPICETIFY_BUILD statusMs=deferred baseUiMs={shellMs} tweaksMs=0 extensionsMs=0 themeMs=deferred totalMs={shellMs} deferredStatus=true");
        SafeTaskService.Forget(LoadSpicetifyStatusAndHydrateAsync(host, configButton, token), "spicetify", "Deferred Spicetify status");
        return Task.CompletedTask;
    }

    private async Task LoadSpicetifyStatusAndHydrateAsync(StackPanel host, Button configButton, CancellationToken token)
    {
        int generation = _navigationGeneration;
        await LoadSpicetifyStatusAndHydrateAsyncPhase(host, configButton, token, generation);
    }
    private void ScheduleDeferredSpicetifyActions(SpicetifyStatus status, CancellationToken token)
    {
        StackPanel? host = _spicetifyActionsBody;
        if (_spicetifyActionsQueued || host == null || host.Children.Count > 0) return;
        int generation = _navigationGeneration;
        _spicetifyActionsQueued = true;
        // A rejected low-priority enqueue must release the pending bit, or the
        // Spicetify action batches can never be scheduled again.
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _spicetifyActionsQueued = false;
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "spicetify" || !ReferenceEquals(_spicetifyActionsBody, host) || host.Children.Count > 0) return;
            var phase = System.Diagnostics.Stopwatch.StartNew();
            BuildSpicetifyPrimaryActions(status, token, host);
            LogService.Info("performance", $"SPICETIFY_ACTIONS_BATCH1 ms={phase.ElapsedMilliseconds} count={host.Children.Count}");
            if (!status.SpicetifyInstalled) return;

            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration ||
                    _section != "spicetify" || !ReferenceEquals(_spicetifyActionsBody, host)) return;
                var batch2 = System.Diagnostics.Stopwatch.StartNew();
                BuildSpicetifyTailBatch2(status, token, host);
                LogService.Info("performance", $"SPICETIFY_ACTIONS_BATCH2 ms={batch2.ElapsedMilliseconds} count={host.Children.Count}");

                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (token.IsCancellationRequested || generation != _navigationGeneration ||
                        _section != "spicetify" || !ReferenceEquals(_spicetifyActionsBody, host)) return;
                    var batch3 = System.Diagnostics.Stopwatch.StartNew();
                    BuildSpicetifyTailBatch3(status, token, host);
                    LogService.Info("performance", $"SPICETIFY_ACTIONS_BATCH3 ms={batch3.ElapsedMilliseconds} count={host.Children.Count}");

                    DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                    {
                        if (token.IsCancellationRequested || generation != _navigationGeneration ||
                            _section != "spicetify" || !ReferenceEquals(_spicetifyActionsBody, host)) return;
                        var batch4 = System.Diagnostics.Stopwatch.StartNew();
                        BuildSpicetifyTailBatch4(token, host);
                        LogService.Info("performance", $"SPICETIFY_ACTIONS_BATCH4 ms={batch4.ElapsedMilliseconds} count={host.Children.Count}");
                    });
                });
            });
        })) _spicetifyActionsQueued = false;
    }

    private void ScheduleDeferredSpicetifySecondary(SpicetifyStatus status, CancellationToken token)
    {
        if (_spicetifySecondaryQueued) return;
        StackPanel? tweaksHost = _spicetifyTweaksBody;
        StackPanel? extensionsHost = _spicetifyExtensionsBody;
        if ((tweaksHost == null || tweaksHost.Children.Count > 0) &&
            (extensionsHost == null || extensionsHost.Children.Count > 0)) return;
        int generation = _navigationGeneration;
        _spicetifySecondaryQueued = true;
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _spicetifySecondaryQueued = false;
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "spicetify" ||
                !ReferenceEquals(_spicetifyTweaksBody, tweaksHost) ||
                !ReferenceEquals(_spicetifyExtensionsBody, extensionsHost))
                return;
            SafeTaskService.Forget(
                BuildDeferredSpicetifySecondaryAsync(status, tweaksHost, extensionsHost, generation, token),
                "spicetify",
                "Deferred tweak/extension UI");
        })) _spicetifySecondaryQueued = false;
    }


}