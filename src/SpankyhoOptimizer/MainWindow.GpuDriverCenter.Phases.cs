using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Storage.Pickers;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private (System.Diagnostics.Stopwatch GpuPhase, Task<GpuDriverInfo?>? DeferredDetection, long DetectionGeneration, long DetectMs, long LiveHeaderStartMs) GpuDetectPhase(CancellationToken token)
    {
        var gpuPhase = System.Diagnostics.Stopwatch.StartNew();
        Task<GpuDriverInfo?>? deferredDetection = null;
        long detectionGeneration = _gpuDetectionGeneration;
        if (_gpuInfo == null)
        {
            if (_gpuPersistentWarmTask?.IsCompletedSuccessfully == true)
                _gpuInfo = _gpuPersistentWarmTask.Result;
        }

        token.ThrowIfCancellationRequested();
        long detectMs = gpuPhase.ElapsedMilliseconds;
        long liveHeaderStartMs = gpuPhase.ElapsedMilliseconds;
        return (gpuPhase, deferredDetection, detectionGeneration, detectMs, liveHeaderStartMs);
    }

    private StackPanel GpuLiveHeaderPhase(Task<GpuDriverInfo?>? deferredDetection, long detectionGeneration, long liveHeaderStartMs, System.Diagnostics.Stopwatch gpuPhase, CancellationToken token)
    {
        var root = new StackPanel { Spacing = 12 };
        long rootMs = gpuPhase.ElapsedMilliseconds - liveHeaderStartMs;

        var liveHeaderHost = new StackPanel { Spacing = 6 };
        root.Children.Add(liveHeaderHost);
        int liveHeaderGeneration = _navigationGeneration;
        return GpuLiveHeaderPhasePhase(liveHeaderStartMs, gpuPhase, token, root, liveHeaderHost, liveHeaderGeneration);
    }

    private (long ActionQueueMs, long HeroCreateMs, long ActionsMs, long HeroMs, long StatsMs, long StatusMs) GpuHeroStatsPhase(StackPanel root, System.Diagnostics.Stopwatch gpuPhase, CancellationToken token)
    {
        long shellStartMs = gpuPhase.ElapsedMilliseconds;
        long actionQueueMs = 0;
        long heroCreateMs = 0;
        StackPanel actions;
        Border hero;
        if (_gpuStaticHero != null && _gpuHeroActionsHost != null && (UseCompactSectionChrome || _gpuInfo != null))
        {
            actions = _gpuHeroActionsHost;
            long actionStartMs = gpuPhase.ElapsedMilliseconds;
            ScheduleGpuHeroActions(actions, token);
            actionQueueMs = gpuPhase.ElapsedMilliseconds - actionStartMs;
            hero = _gpuStaticHero;
            // Cache reuse is normal; log only a suspicious still-attached
            // element or a costly prepare path. The standard GPU build phase
            // already captures slow navigations.
            if (hero.Parent != null || gpuPhase.ElapsedMilliseconds >= 8)
                LogService.Info("performance", $"GPU_INTRO_CACHE_HIT detached={hero.Parent == null} actions={actions.Children.Count}");
        }
        else
        {
            actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            _gpuHeroActionsHost = actions;
            long actionStartMs = gpuPhase.ElapsedMilliseconds;
            ScheduleGpuHeroActions(actions, token);
            actionQueueMs = gpuPhase.ElapsedMilliseconds - actionStartMs;
            long heroStartMs = gpuPhase.ElapsedMilliseconds;
            // Compact chrome is the normal Graphics layout. Avoid allocating
            // the unused vendor/detail strings for the legacy visual hero.
            hero = UseCompactSectionChrome
                ? BuildNeutralSectionIntro("Graphics", "GPU, ovladače a herní grafická nastavení na jednom místě.", actions)
                : BuildModernSectionHero(
                    "gpu", "Graphics", "GPU, ovladače a herní grafická nastavení na jednom místě.",
                    _gpuInfo?.Vendor ?? "GPU",
                    _gpuInfo == null ? "Detekce grafické karty probíhá…" : $"{_gpuInfo.Name} • driver {_gpuInfo.DisplayVersion}",
                    actions);
            heroCreateMs = gpuPhase.ElapsedMilliseconds - heroStartMs;
            // Intro text does not depend on live detection in compact mode.
            // Reuse it even while GPU hardware detection is still pending.
            if (UseCompactSectionChrome || _gpuInfo != null)
                _gpuStaticHero = hero;
        }
        long actionsMs = gpuPhase.ElapsedMilliseconds - shellStartMs;
        AttachCachedElement(hero);
        long heroMs = gpuPhase.ElapsedMilliseconds - shellStartMs - actionsMs;

        _gpuStatsHost = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
        var gpuStatsHost = _gpuStatsHost;
        int gpuGeneration = _navigationGeneration;
        // Attach the lightweight empty host at its final location BEFORE
        // capturing the GPU page cache. The previous outer deferred callback
        // could run after snapshot and append all three stats tiles at the
        // bottom of the page during a fast GPU -> other -> GPU return.
        // Native feature tiles still materialize on Low-priority dispatcher.
        ContentStack.Children.Add(gpuStatsHost);
        ScheduleGpuStatsShell(gpuStatsHost, token, gpuGeneration);
        long statsMs = gpuPhase.ElapsedMilliseconds - shellStartMs - actionsMs - heroMs;

        // Reserve the Driver status slot synchronously, but defer its cold
        // native surface construction. A release smoke recorded 44ms inside
        // BuildSectionSurface here, on the 55ms GPU first-paint hot path.
        // This stable slot also belongs to any subsequent GPU cache snapshot.
        _gpuDriverStatusHost = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
        _gpuDriverStatusBody = root;
        ContentStack.Children.Add(_gpuDriverStatusHost);
        ScheduleGpuDriverStatusSurface(_gpuDriverStatusHost, root, token, gpuGeneration);
        long statusMs = gpuPhase.ElapsedMilliseconds - shellStartMs - actionsMs - heroMs - statsMs;
        return (actionQueueMs, heroCreateMs, actionsMs, heroMs, statsMs, statusMs);
    }

    private void GpuCardsPhase(System.Diagnostics.Stopwatch gpuPhase, long detectMs, CancellationToken token, long actionQueueMs, long heroCreateMs, long actionsMs, long heroMs, long statsMs, long statusMs, Task<GpuDriverInfo?>? deferredDetection, long detectionGeneration)
    {
        long baseUiMs = gpuPhase.ElapsedMilliseconds;
        if (baseUiMs - detectMs >= 8)
        {
            LogService.Info("performance", $"GPU_BASE_UI_PHASE actionsMs={actionsMs} heroMs={heroMs} statsMs={statsMs} statusMs={statusMs} totalMs={baseUiMs - detectMs}");
            LogService.Info("performance", $"GPU_BASE_UI_DETAIL actionQueueMs={actionQueueMs} heroCreateMs={heroCreateMs} unaccountedMs={Math.Max(0, actionsMs - actionQueueMs - heroCreateMs)} reused={_gpuInfo != null && _gpuStaticHero != null}");
        }
        _gpuDriverCardsHost = new StackPanel { Spacing = 10 };
        ContentStack.Children.Add(_gpuDriverCardsHost);
        ScheduleGpuDriverCards(token);
        long cardsMs = gpuPhase.ElapsedMilliseconds;
        long totalMs = cardsMs;
        if (detectMs > 0 || totalMs >= 20)
            LogService.Info("performance", $"GPU_UI_PHASE detectMs={detectMs} baseUiMs={baseUiMs - detectMs} cardsMs={cardsMs - baseUiMs} totalMs={totalMs} detected={_gpuInfo != null}");

        // A superseded navigation should not initiate a fresh GPU probe.
        // The next active GPU visit starts it normally.
        if (_gpuInfo == null && !token.IsCancellationRequested)
            deferredDetection = _gpuDeferredDetectionTask ??= ResolveGpuInfoDeferredAsync();
        if (!token.IsCancellationRequested && _gpuInfo == null && deferredDetection != null)
        {
            int navigationGeneration = _navigationGeneration;
            SafeTaskService.Forget(HydrateGpuDriverCenterAsync(deferredDetection, detectionGeneration, token, navigationGeneration), "gpu", "Deferred GPU detection");
        }
        return;
    }
}
