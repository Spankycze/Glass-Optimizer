using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private bool _powerProfileRunning;
    private StackPanel? _networkAdvancedBody;
    private bool _networkAdvancedLoadQueued;
    private int _networkAdvancedLoadGeneration;


    private async Task ApplyPerformancePowerAsync()
    {
        if (_powerProfileRunning) return;
        _powerProfileRunning = true;
        try
        {
            LogService.Info("POWER_RECOMMENDED_PROGRESS_START");
            int exitCode = await RunPowerProfileProgressPopupAsync();
            if (exitCode == -2)
            {
                LogService.Info("power", "Power Recommended was cancelled from the progress popup.");
                InvalidatePowerPageCache();
                PowerPlanStateService.InvalidateCache();
                try
                {
                    await PowerPlanStateService.ReadAsync(forceRefresh: true);
                }
                catch (Exception ex)
                {
                    LogService.Error("power", "Power cancel reconcile read-back failed", ex);
                }
                if (_section == "power")
                    await ShowSectionAsync("power");
                return;
            }
            if (exitCode != 0)
            {
                LogService.Error("Power Recommended progress finished with ExitCode=" + exitCode);
                InvalidatePowerPageCache();
                PowerPlanStateService.InvalidateCache();
                try
                {
                    await PowerPlanStateService.ReadAsync(forceRefresh: true);
                }
                catch (Exception ex)
                {
                    LogService.Error("power", "Power failed-apply reconcile read-back failed", ex);
                }
                if (_section == "power")
                    await ShowSectionAsync("power");
                return;
            }
            InvalidatePowerPageCache();
            PowerPlanStateService.InvalidateCache();
            var verify = await PowerPlanStateService.ReadAsync(forceRefresh: true);
            var state = EvaluateCriticalPowerState(verify);
            if (!state.ActiveOk || state.Drift > 0)
            {
                string detail = $"Aktivní plán: {verify.ActivePlan} • critical drift: {state.Drift}/{state.Total}";
                LogService.Error("POWER_RECOMMENDED_VERIFY_FAIL " + detail);
                ShowActionFeedback("Power Plan", ActionFeedbackKind.Failed, detail);
            }
            else
            {
                ShowActionFeedback("Power Plan", ActionFeedbackKind.Verified,
                    $"Spankyho Performance je aktivní • ověřeno {state.Total}/{state.Total}.");
            }
            if (_section == "power")
            {
                await Task.Delay(80);
                await ShowSectionAsync("power");
            }
            LogService.Info($"POWER_RECOMMENDED_PROGRESS_OK active={state.ActiveOk} criticalDrift={state.Drift}/{state.Total}");
        }
        catch (Exception ex)
        {
            LogService.Error("Hardware Max Performance UI failed", ex);
            ShowActionFeedback("Power Plan", ActionFeedbackKind.Failed, ex.Message);
            await ShowMessageAsync("Power Plan", "Akci se nepodařilo dokončit: " + ex.Message);
        }
        finally { _powerProfileRunning = false; }
    }

    internal async Task ShowPowerPreviewAsync()
    {
        _section = "power";
        await ShowSectionAsync("power");
        LogService.Info("POWER_PREVIEW_READY");
    }

    internal async Task RunPowerRenderSmokeAsync()
    {
        // The cached AI status is refreshed at a bounded cadence on rapid page
        // re-entry, but an empty first-render panel must always be populated.
        DateTime fixedUtc = new(2026, 10, 10, 12, 0, 0, DateTimeKind.Utc);
        if (ShouldRefreshCachedAiPowerControls(1, fixedUtc.AddSeconds(-1), fixedUtc) ||
            !ShouldRefreshCachedAiPowerControls(0, fixedUtc.AddSeconds(-1), fixedUtc) ||
            !ShouldRefreshCachedAiPowerControls(1, fixedUtc.AddSeconds(-4), fixedUtc))
            throw new InvalidOperationException("Cached AI Power controls refresh interval policy regressed.");
        if (!_powerCardFactoryPrewarmed)
            await PrewarmPowerCardFactoryAfterFirstRenderAsync();
        if (!_powerCardFactoryPrewarmed)
            throw new InvalidOperationException("Power card factory prewarm did not complete before render smoke.");

        await PowerPlanStateService.ReadAsync(forceRefresh: true);
        InvalidatePowerPageCache();

        var sw = Stopwatch.StartNew();
        await ShowSectionAsync("power", forceNavigation: true);
        sw.Stop();

        if (sw.ElapsedMilliseconds > 75)
            throw new InvalidOperationException($"Power render too slow with warm snapshot: {sw.ElapsedMilliseconds} ms.");

        // A rapid switch must not lose unfinished deferred Power batches.
        // The cached tree may contain zero, partial, or completed card lists.
        await ShowSectionAsync("settings");
        await ShowSectionAsync("power");

        for (int i = 0; i < 40 && _powerActionsHost is not { Children.Count: >= 1 }; i++)
            await Task.Delay(25);
        if (_powerActionsHost is not { Children.Count: >= 1 })
            throw new InvalidOperationException("Power deferred Recommended action did not materialize after render.");

        for (int i = 0; i < 80 &&
             (_powerRecommendedSettings == null ||
              _powerRecommendedHost == null ||
              _powerRecommendedHost.Children.Count < _powerRecommendedSettings.Length); i++)
            await Task.Delay(25);

        int expectedRecommended = _powerRecommendedSettings?.Length ?? 0;
        int actualRecommended = _powerRecommendedHost?.Children.Count ?? 0;
        if (expectedRecommended <= 0 || actualRecommended != expectedRecommended ||
            _powerRecommendedRendered != expectedRecommended)
            throw new InvalidOperationException(
                $"Power Recommended render incomplete: expected={expectedRecommended} actual={actualRecommended} rendered={_powerRecommendedRendered}.");

        for (int i = 0; i < 80 &&
             (_powerAdvancedSettings == null ||
              _powerAdvancedHost == null ||
              _powerAdvancedHost.Children.Count < _powerAdvancedSettings.Length); i++)
            await Task.Delay(25);

        int expectedAdvanced = _powerAdvancedSettings?.Length ?? 0;
        int actualAdvanced = _powerAdvancedHost?.Children.Count ?? 0;
        if (expectedAdvanced <= 0 || actualAdvanced != expectedAdvanced ||
            _powerAdvancedRendered != expectedAdvanced)
            throw new InvalidOperationException(
                $"Power Advanced render incomplete: expected={expectedAdvanced} actual={actualAdvanced} rendered={_powerAdvancedRendered}.");

        if (_powerPageCache == null || _powerPageCache.Count == 0)
            throw new InvalidOperationException("Power page cache was not captured after warm render.");
        var firstRoot = _powerPageCache[0];
        var pinnedPowerHost = ContentStack;

        await ShowSectionAsync("settings");
        if (!ReferenceEquals(_persistentPowerHost, pinnedPowerHost) ||
            pinnedPowerHost.Visibility != Visibility.Collapsed ||
            !pinnedPowerHost.Children.Contains(firstRoot) ||
            !_contentLayerHost.Children.Contains(pinnedPowerHost))
            throw new InvalidOperationException("Power cached visual tree was not safely parked for rapid reuse.");
        var cacheSw = Stopwatch.StartNew();
        await ShowSectionAsync("power");
        cacheSw.Stop();
        if (!ReferenceEquals(ContentStack, pinnedPowerHost) ||
            pinnedPowerHost.Visibility != Visibility.Visible ||
            !ReferenceEquals(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(firstRoot), pinnedPowerHost))
            throw new InvalidOperationException("Power pinned visual tree was reparented or remained hidden.");
        if (!_powerPageCacheAttached)
            throw new InvalidOperationException("Power page cache was not reattached.");
        if (_powerPageCache == null || _powerPageCache.Count == 0 || !ReferenceEquals(_powerPageCache[0], firstRoot))
            throw new InvalidOperationException("Power cached UI tree was rebuilt instead of reused.");
        if (cacheSw.ElapsedMilliseconds > 20)
            throw new InvalidOperationException($"Power cached navigation too slow: {cacheSw.ElapsedMilliseconds} ms.");
        LogService.Info("performance", $"POWER_CACHE_SMOKE_OK attachMs={cacheSw.ElapsedMilliseconds} ttlMs={PowerPageCacheTtl.TotalMilliseconds:0}");

        // The cached whole host remains attached for rapid bounces, then its
        // Loaded lifetime ends after navigation settles without rebuilding cards.
        await ShowSectionAsync("settings");
        for (int i = 0; i < 30 && _contentLayerHost.Children.Contains(pinnedPowerHost); i++)
            await Task.Delay(100);
        if (_contentLayerHost.Children.Contains(pinnedPowerHost) ||
            !pinnedPowerHost.Children.Contains(firstRoot))
            throw new InvalidOperationException("Idle Power host failed to detach intact.");
        await ShowSectionAsync("power");
        if (!ReferenceEquals(ContentStack, pinnedPowerHost) ||
            !ReferenceEquals(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(firstRoot), pinnedPowerHost))
            throw new InvalidOperationException("Detached Power host was not restored intact.");

        await ShowSectionAsync("settings");
        _powerPageCacheAt = DateTime.UtcNow - PowerPageCacheTtl - TimeSpan.FromSeconds(1);
        await ShowSectionAsync("power");
        if (_persistentPowerHost != null || _contentLayerHost.Children.Contains(pinnedPowerHost) ||
            _powerPageCache is not { Count: > 0 } || ReferenceEquals(_powerPageCache[0], firstRoot))
            throw new InvalidOperationException("Expired hidden Power tree survived navigation or was reused.");

        var rebuiltPowerHost = ContentStack;
        await ShowSectionAsync("settings");
        InvalidatePowerPageCache();
        if (_persistentPowerHost != null || _contentLayerHost.Children.Contains(rebuiltPowerHost))
            throw new InvalidOperationException("Invalidated hidden Power tree remained attached.");
        await ShowSectionAsync("power");

        // Abandon the first deferred batches before they run, then return to the cached
        // tree. A stale callback must not clear the new generation's pending flags or
        // leave the page with missing Recommended/Advanced cards and action buttons.
        InvalidatePowerPageCache();
        await ShowSectionAsync("settings");
        await ShowSectionAsync("power");
        await ShowSectionAsync("settings");
        await ShowSectionAsync("power");
        for (int i = 0; i < 100; i++)
        {
            if (_powerSummaryHost is { Children.Count: > 0 } &&
                _powerActionsHost is { Children.Count: > 0 } &&
                _powerRecommendedSettings != null && _powerRecommendedHost != null &&
                _powerRecommendedHost.Children.Count == _powerRecommendedSettings.Length &&
                _powerAdvancedSettings != null && _powerAdvancedHost != null &&
                _powerAdvancedHost.Children.Count == _powerAdvancedSettings.Length)
                break;
            await Task.Delay(25);
        }
        if (_powerSummaryHost is not { Children.Count: > 0 } ||
            _powerActionsHost is not { Children.Count: > 0 } ||
            _powerRecommendedSettings == null || _powerRecommendedHost?.Children.Count != _powerRecommendedSettings.Length ||
            _powerAdvancedSettings == null || _powerAdvancedHost?.Children.Count != _powerAdvancedSettings.Length)
            throw new InvalidOperationException("Power bounce lost a deferred summary, action, or card batch.");
        LogService.Info("power", "POWER_DEFERRED_BOUNCE_SMOKE_OK");

        var adaptive = PerformanceProfilesService.GetAdaptivePowerProfile();
        if (adaptive.Epp is < 0 or > 100 || adaptive.CoreMin is < 1 or > 100 ||
            adaptive.IncThreshold is < 0 or > 100 || adaptive.DecThreshold is < 0 or > 100)
            throw new InvalidOperationException($"Adaptive power profile is invalid: EPP={adaptive.Epp} CoreMin={adaptive.CoreMin} Inc={adaptive.IncThreshold} Dec={adaptive.DecThreshold}.");
        LogService.Info("power", $"POWER_ADAPTIVE_PROFILE_SMOKE_OK arch={adaptive.Architecture} logical={adaptive.LogicalProcessors} epp={adaptive.Epp} coreMin={adaptive.CoreMin} inc={adaptive.IncThreshold} dec={adaptive.DecThreshold}");
        LogService.Info("performance", $"POWER_RENDER_SMOKE_OK renderMs={sw.ElapsedMilliseconds}");
    }


}
