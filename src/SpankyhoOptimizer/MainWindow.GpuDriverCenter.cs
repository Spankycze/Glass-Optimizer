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
    private GpuDriverInfo? _gpuInfo;
    private DriverReleaseInfo? _gpuOfficialRelease;
    private DriverReleaseInfo? _gpuExostenzaRelease;
    private string? _gpuDownloadedPackage;
    private TextBlock? _gpuNameText;
    private TextBlock? _gpuInstalledText;
    private TextBlock? _gpuOfficialText;
    private TextBlock? _gpuCommunityText;
    private TextBlock? _gpuDriverStatus;
    private TextBlock? _gpuUpdateBadge;
    private Border? _gpuNameTile;
    private Border? _gpuDriverTile;
    private Border? _gpuExostenzaCard;
    private Task<GpuDriverInfo?>? _gpuDeferredDetectionTask;
    private void BuildGpuDriverCenter(CancellationToken token = default)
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

        var root = new StackPanel { Spacing = 12 };
        long rootMs = gpuPhase.ElapsedMilliseconds - liveHeaderStartMs;

        var liveHeaderHost = new StackPanel { Spacing = 6 };
        root.Children.Add(liveHeaderHost);
        int liveHeaderGeneration = _navigationGeneration;
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested ||
                liveHeaderGeneration != _navigationGeneration ||
                _section != "gpu" ||
                liveHeaderHost.Children.Count > 0)
                return;

            var liveHeaderSw = System.Diagnostics.Stopwatch.StartNew();
            string gpuName = _gpuInfo?.Name ?? "Detekuji GPU…";
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };

            _gpuNameText = new TextBlock
            {
                Text = gpuName,
                FontSize = 19,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextPrimaryBrush(),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleRow.Children.Add(_gpuNameText);

            _gpuUpdateBadge = new TextBlock
            {
                Text = "NEZKONTROLOVÁNO",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = InfoBrush(),
                VerticalAlignment = VerticalAlignment.Center
            };
            titleRow.Children.Add(new Border
            {
                Background = AccentSoftBrush(),
                BorderBrush = SectionBorderBrush(),
                BorderThickness = new Thickness(_darkTheme ? 1.1 : 1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 3, 8, 3),
                Child = _gpuUpdateBadge
            });
            liveHeaderHost.Children.Add(titleRow);

            _gpuDriverStatus = new TextBlock
            {
                Text = _gpuInfo == null ? "Detekce GPU probíhá na pozadí." : "Připraveno.",
                FontSize = 12.5,
                Foreground = TextSecondaryBrush(),
                TextWrapping = TextWrapping.Wrap
            };
            liveHeaderHost.Children.Add(_gpuDriverStatus);
            LogService.Info("performance",
                $"GPU_LIVE_HEADER_DEFERRED totalMs={liveHeaderSw.ElapsedMilliseconds} detected={_gpuInfo != null}");
        }))
        {
            LogService.Info("performance", "GPU_LIVE_HEADER_DEFERRED queue=false");
        }
        long liveHeaderMs = gpuPhase.ElapsedMilliseconds - liveHeaderStartMs;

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

    private void ScheduleGpuDriverStatusSurface(StackPanel host, StackPanel body, CancellationToken token, int generation)
    {
        if (ReferenceEquals(_gpuDriverStatusQueuedHost, host) || host.Children.Count > 0) return;
        _gpuDriverStatusQueuedHost = host;
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (ReferenceEquals(_gpuDriverStatusQueuedHost, host))
                _gpuDriverStatusQueuedHost = null;
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "gpu" || !ReferenceEquals(_gpuDriverStatusHost, host) ||
                !ReferenceEquals(_gpuDriverStatusBody, body) || host.Parent == null ||
                host.Children.Count > 0)
                return;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            host.Children.Add(BuildSectionSurface(
                "gpu", "Driver status", "Kontrola, stažení a instalace grafických ovladačů", body));
            LogService.Info("performance", $"GPU_STATUS_SURFACE_DEFERRED ms={sw.ElapsedMilliseconds}");
        }))
        {
            if (ReferenceEquals(_gpuDriverStatusQueuedHost, host))
                _gpuDriverStatusQueuedHost = null;
        }
    }


}
