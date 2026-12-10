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
    private Task NavigateMainSectionFromUiAsync(string section)
    {
        if (string.Equals(_section, section, StringComparison.OrdinalIgnoreCase))
            return Task.CompletedTask;
        return ShowSectionAsync(section);
    }

    private Task NavigateSubSectionFromUiAsync(string section, string sub)
    {
        bool sameSection = string.Equals(_section, section, StringComparison.OrdinalIgnoreCase);
        if (sameSection && string.Equals(_sub, sub, StringComparison.Ordinal))
            return Task.CompletedTask;

        _sub = sub;
        // A changed sub-tab within the same section must not be mistaken for
        // a redundant sidebar click. Keep the fast skip for unchanged tabs.
        return ShowSectionAsync(section, forceNavigation: sameSection);
    }


    private async Task ShowSectionAsync(string key, bool forceNavigation = false)
    {
        if (string.Equals(key, "services", StringComparison.OrdinalIgnoreCase))
        {
            key = "components";
            _sub = "Služby";
        }
        else if (string.Equals(key, "drivers", StringComparison.OrdinalIgnoreCase))
        {
            key = "components";
            _sub = "Ovladače";
        }
        else if (string.Equals(key, "tasks", StringComparison.OrdinalIgnoreCase))
        {
            key = "components";
            _sub = "Task Scheduler";
        }

        if (string.Equals(key, "lianli", StringComparison.OrdinalIgnoreCase))
        {
            var supported = await Task.Run(LianLiSlInfinityService.Detect).ConfigureAwait(true);
            if (!supported.Present)
                return;
        }

        if (!forceNavigation && TrySkipRedundantSameSectionNavigation(key))
        {
            _lastNavigationErrorId = null;
            _lastNavigationUtc = DateTime.UtcNow;
            SchedulePageScrollPolicyRefresh();
            return;
        }

        int generation = Interlocked.Increment(ref _navigationGeneration);
        var sw = Stopwatch.StartNew();

        // The persistent content host may be swapped while attaching a cached
        // section. Remember whether this exact loaded host was already reset
        // here so its native animations are not stopped twice at navigation end.
        FrameworkElement originalNavigationHost = ContentStack;
        bool originalNavigationHostReset = originalNavigationHost.IsLoaded;
        AnimateSectionOut(ContentStack);
        CancelActiveProgressOperationForNavigation();

        // One CTS owns both superseded-navigation cancellation and the 20s timeout.
        // This replaces the former watchdog CTS + linked section CTS pair on every click.
        long cancelStartMs = sw.ElapsedMilliseconds;
        var previousNavigationCts = _loadCts;
        _loadCts = null;
        if (previousNavigationCts != null)
        {
            Task cancellation = previousNavigationCts.CancelAsync();
            if (cancellation.IsCompleted)
            {
                previousNavigationCts.Dispose();
            }
            else
            {
                SafeTaskService.Forget(
                    DisposeNavigationCancellationAsync(previousNavigationCts, cancellation),
                    "navigation",
                    "Previous navigation cancellation cleanup");
            }
        }
        long cancelMs = sw.ElapsedMilliseconds - cancelStartMs;
        var navigationCts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        _loadCts = navigationCts;
        CancellationToken token = navigationCts.Token;

        try
        {
            long navSetupMs = sw.ElapsedMilliseconds;
            await ShowSectionCoreAsync(key, generation, token);
            long buildMs = sw.ElapsedMilliseconds;
            // The 20s timeout guards the foreground navigation build only. Deferred work for the
            // active section should stay alive until the next navigation cancels this CTS.
            navigationCts.CancelAfter(Timeout.InfiniteTimeSpan);
            if (generation == _navigationGeneration)
            {
                _initialSectionNavigationCompleted = true;
                _lastNavigationErrorId = null;
                _lastNavigationUtc = DateTime.UtcNow;
                long layoutStartMs = sw.ElapsedMilliseconds;
                EnsureVisibleSectionLayout(key,
                    originalNavigationHostReset && ReferenceEquals(originalNavigationHost, ContentStack));
                // Recover a missed first-paint GPU intro prewarm after returning to Overview.
                // Deferred window setup owns the initial attempt; never block first activation.
                if (key == "overview" && _deferredWindowSetupCompleted && _gpuStaticHero == null)
                    QueueGpuIntroPrewarm();
                long layoutMs = sw.ElapsedMilliseconds - layoutStartMs;

                // EnsureVisibleSectionLayout already restores the persistent ContentStack
                // composition state. A second queued visual reset is duplicate native work;
                // schedule only the coalesced scroll-policy pass after navigation completes.
                SchedulePageScrollPolicyRefresh();

                long totalMs = sw.ElapsedMilliseconds;
                // Diagnose the occasional 25ms strict System foreground gate
                // without sampling process counters or changing the hot path.
                // The known 29ms outlier had wrapper setup=13 and core=16ms,
                // coincident with unrelated Driver factory prewarm.
                if (key == "system" && totalMs >= 25)
                    LogService.Info("performance",
                        $"SYSTEM_NAV_SLOW totalMs={totalMs} setupMs={navSetupMs} cancelMs={cancelMs} coreMs={buildMs - navSetupMs} postCoreMs={layoutStartMs - buildMs} layoutMs={layoutMs}");
                if (key == "gpu" && totalMs >= 35)
                    LogService.Info("performance", $"GPU_NAV_WRAPPER_DIAG totalMs={totalMs} setupMs={navSetupMs} coreMs={buildMs - navSetupMs} postCoreMs={layoutStartMs - buildMs} layoutMs={layoutMs} tailMs={totalMs - layoutStartMs - layoutMs}");
                if (totalMs >= 20 && LogService.PerformanceDiagnosticsEnabled)
                {
                    // Reading working set, handles and GC statistics here used
                    // to inflate the actual foreground navigation time (including
                    // cold System render). Keep exact navigation timing and sample
                    // process counters on the LOW priority dispatcher after the
                    // first frame, never synchronously in the navigation path.
                    long measuredMs = totalMs;
                    long measuredCoreMs = buildMs - navSetupMs;
                    long measuredCancelMs = cancelMs;
                    long measuredLayoutMs = layoutMs;
                    DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                    {
                        if (generation != _navigationGeneration) return;
                        var memory = PerformanceTelemetryService.GetSnapshot();
                        LogService.Info("navigation", $"{key} ready ms={measuredMs} coreMs={measuredCoreMs} cancelMs={measuredCancelMs} layoutMs={measuredLayoutMs} wsMB={memory.WorkingSetMb} privateMB={memory.PrivateMb} managedMB={memory.ManagedMb} handles={memory.Handles} gc0={memory.Gen0} scrollPolicy=coalesced telemetry=deferred");
                    });
                }
            }
        }
        catch (OperationCanceledException) when (generation != _navigationGeneration)
        {
            if (sw.ElapsedMilliseconds >= 100)
                LogService.Info("navigation", $"{key} cancelled gen={generation} ms={sw.ElapsedMilliseconds}");
        }
        catch (OperationCanceledException ex) when (generation == _navigationGeneration && token.IsCancellationRequested)
        {
            var timeout = new TimeoutException($"section:{key} překročil timeout 20s.", ex);
            LogService.Error("watchdog", $"section:{key} timed out", timeout);
            CrashFingerprintService.Record(timeout, "navigation", key);
            string id = ErrorService.NewCorrelationId(); SectionFailureService.Fail(key, id); _lastNavigationErrorId = id; _lastNavigationUtc = DateTime.UtcNow;
            Interlocked.Increment(ref _navigationFailureCount);
            LogService.Error("navigation", $"{key} failed id={id} gen={generation}", timeout);
            RenderSectionError(key, id, timeout, generation);
        }
        catch (Exception ex)
        {
            if (generation != _navigationGeneration)
            {
                LogService.Info("navigation",
                    $"{key} stale failure ignored gen={generation} currentGen={_navigationGeneration} type={ex.GetType().Name}");
                return;
            }

            await navigationCts.CancelAsync();

            CrashFingerprintService.Record(ex, "navigation", key);
            string id = ErrorService.NewCorrelationId();
            SectionFailureService.Fail(key, id);
            _lastNavigationErrorId = id;
            _lastNavigationUtc = DateTime.UtcNow;
            Interlocked.Increment(ref _navigationFailureCount);
            LogService.Error("navigation", $"{key} failed id={id} gen={generation}", ex);
            RenderSectionError(key, id, ex, generation);
        }
    }


    private DispatcherTimer? _pageScrollSettleTimer;
    private EventHandler<object>? _pageScrollSettleTimerTickHandler;
    private long _lastPageScrollResizeTicks;
    private const int PageScrollResizeQuietMilliseconds = 110;


}
