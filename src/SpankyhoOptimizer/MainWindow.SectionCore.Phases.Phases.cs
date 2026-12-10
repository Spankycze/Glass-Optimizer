using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow : Window
{

    private async Task ShowSectionRenderPhaseAsyncPhase(string key, CancellationToken token, int generation, string tweakCacheKey, Stopwatch? systemForeground, long systemCatalogMs, bool deferSystemCatalog, System.Diagnostics.Stopwatch renderTailPerf, bool renderFirst, TweakDefinition[] lazyTweaks, TweakDefinition[] immediateTweaks, long splitTweaksMs, bool staleDetection)
    {
        if (renderFirst)
        {
            var phase = Stopwatch.StartNew();
            if (key == "network")
            {
                _networkTweakHost = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch };
                ContentStack.Children.Add(_networkTweakHost);
                ScheduleNetworkTweakCards(token);
            }
            else if (key == "storage")
            {
                _storageTweakHost = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch };
                ContentStack.Children.Add(_storageTweakHost);
                ScheduleStorageTweakCards(token);
            }
            else if (key == "system")
            {
                // Only an empty host exists before the first deferred System
                // render. Attach it in that same Low-priority callback so a
                // cold native visual-tree insertion cannot block foreground
                // navigation during a rapid multi-section smoke/user tour.
                _systemVirtualHost = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
                ScheduleSystemVirtualCards(token);
            }
            else
            {
                BuildTweakCards();
            }
            long cardsMs = phase.ElapsedMilliseconds;
            if (key == "system" && systemForeground != null && systemForeground.ElapsedMilliseconds >= 12)
                LogService.Info("performance", $"SYSTEM_FOREGROUND_PHASE catalogMs={systemCatalogMs} preRenderMs={systemForeground.ElapsedMilliseconds - systemCatalogMs - cardsMs} cardsMs={cardsMs} totalMs={systemForeground.ElapsedMilliseconds}");
            if (key == "network") CaptureNetworkPageCache();
            if (key == "update") CaptureUpdatePageCache();
            if (key == "system" && _systemVirtualRowsCache != null) CaptureSystemPageCache();
            if (key == "privacy") CapturePrivacyPageCache();
            if (key == "ui") CaptureUiPageCache();
            // Zero-ms navigation must not queue two performance.log writes.
            // Slow paths still retain both diagnostics for investigation.
            long tailMs = renderTailPerf.ElapsedMilliseconds;
            if (cardsMs >= 5 || tailMs >= 12)
            {
                if (key is "network" or "storage" or "gpu")
                    LogService.Info("performance", $"RENDER_TAIL_PHASE section={key} splitMs={splitTweaksMs} cardsMs={cardsMs} totalMs={tailMs}");
                LogService.Info("performance", $"TWEAK_UI_PHASE section={key} count={_tweaks.Count} cardsMs={cardsMs}");
            }
            if (key == "storage")
            {
                int storageDeferredGeneration = generation;
                TweakDefinition[] storageDeferredTweaks = _tweaks.ToArray();
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (token.IsCancellationRequested || storageDeferredGeneration != _navigationGeneration || _section != "storage") return;
                    SafeTaskService.Forget(RunStorageDeferredStateAfterSettleAsync(tweakCacheKey, storageDeferredTweaks, staleDetection, token, storageDeferredGeneration), "storage", "Deferred storage state");
                });
            }
            else if (!deferSystemCatalog)
            {
                // A deferred first-System catalog schedules its own state
                // detection after the root has its real 57 model definitions.
                ScheduleRenderFirstBackground(key, tweakCacheKey, _tweaks.ToArray(), staleDetection, token);
            }
            return;
        }
        if (staleDetection)
        {
            await _engine.DetectAsync(immediateTweaks, token);
            ThrowIfNavigationStale(generation, token);
            _tweakCacheTime[tweakCacheKey] = DateTime.UtcNow;
        }
        await BuildHardwareRecommendedPanelAsync(key, _tweaks, token);
        ThrowIfNavigationStale(generation, token);
        BuildTweakCards();
        if (lazyTweaks.Length > 0) SafeTaskService.Forget(DetectLazyTweaksAsync(key, lazyTweaks, token), "tweaks", "Lazy detect " + key);
    }
}
