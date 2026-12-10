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

    private async Task NavigationCorePhaseAsync(string key, int generation, Stopwatch sw, CancellationToken token, CancellationTokenSource navigationCts, FrameworkElement originalNavigationHost, bool originalNavigationHostReset, long cancelMs)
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
}

