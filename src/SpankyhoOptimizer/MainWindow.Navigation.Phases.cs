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

    private async Task<(bool Handled, string Key)> NavigationRoutingPhaseAsync(string key, bool forceNavigation)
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
                return (true, key);
        }

        if (!forceNavigation && TrySkipRedundantSameSectionNavigation(key))
        {
            _lastNavigationErrorId = null;
            _lastNavigationUtc = DateTime.UtcNow;
            SchedulePageScrollPolicyRefresh();
            return (true, key);
        }
        return (false, key);
    }

    private (int Generation, Stopwatch Sw, FrameworkElement OriginalNavigationHost, bool OriginalNavigationHostReset, long CancelMs, CancellationToken Token, CancellationTokenSource NavigationCts) NavigationSetupPhase()
    {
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
        return (generation, sw, originalNavigationHost, originalNavigationHostReset, cancelMs, token, navigationCts);
    }

    private async Task NavigationBodyPhaseAsync(string key, int generation, Stopwatch sw, CancellationToken token,
        FrameworkElement originalNavigationHost, bool originalNavigationHostReset, long cancelMs, CancellationTokenSource navigationCts)
    {
        try
        {
            long navSetupMs = sw.ElapsedMilliseconds;
            await NavigationCorePhaseAsync(key, generation, sw, token, navigationCts, originalNavigationHost, originalNavigationHostReset, cancelMs);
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
}

