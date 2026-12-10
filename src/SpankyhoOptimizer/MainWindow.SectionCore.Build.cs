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

    private void BuildSubSelector(string key, CancellationToken token, int generation, Stopwatch navPhase)
    {
        long subSelectorStartMs = navPhase.ElapsedMilliseconds;
        if (_subOptions.TryGetValue(key, out string[] value))
        {
            if (_sub == null)
            {
                _sub = value[0];
            }
            if (Array.IndexOf(value, _sub) < 0)
            {
                _sub = value[0];
            }
            bool deferComponentsServiceSelector =
                key == "components" && string.Equals(_sub, "Služby", StringComparison.Ordinal);
            if (!deferComponentsServiceSelector)
            {
                BuildSubSelector(key, value);
            }
            else
            {
                int selectorGeneration = generation;
                string[] selectorOptions = value;
                SafeTaskService.Forget(
                    CompleteDeferredComponentsSelectorAsync(selectorOptions, selectorGeneration, token),
                    "components",
                    "Deferred Components selector");
            }
        }
        else
        {
            _sub = null;
        }
        long subSelectorMs = navPhase.ElapsedMilliseconds - subSelectorStartMs;
        if (subSelectorMs >= 5)
            LogService.Info("performance", $"NAV_SUBSELECTOR_PHASE section={key} sub={_sub ?? "-"} ms={subSelectorMs}");
    }

    private async Task<bool> BuildSectionPageAsync(string key, CancellationToken token, int generation, Stopwatch navPhase)
    {
        if (key == "overview")
        {
            await BuildOverviewDashboardAsync(token);
            return true;
        }
        if (key == "power")
        {
            await BuildPowerPlanAsync(token);
            return true;
        }
        if (key == "debloat")
        {
            _debloatActionToken = token;
            if (TryAttachDebloatPageCache()) return true;
            await BuildDebloatPageAsync(token);
            ThrowIfNavigationStale(generation, token);
            CaptureDebloatPageCache();
            return true;
        }
        if (key == "fixer")
        {
            await BuildFixerPageAsync(token);
            return true;
        }
        if (key == "restore")
        {
            await BuildRestorePageAsync(token);
            return true;
        }
        if (key == "logs")
        {
            BuildLogsPageAsync(token);
            return true;
        }
        if (key == "extensions")
        {
            await BuildExtensionsPageAsync(token);
            return true;
        }
        if (key == "spicetify")
        {
            await BuildSpicetifyPageAsync(token);
            return true;
        }
        if (key == "themes")
        {
            if (!TryAttachThemesPageCache())
            {
                BuildThemesPage();
                CaptureThemesPageCache();
            }
            return true;
        }
        if (key == "powershell")
        {
            await BuildPowerShellPageAsync(token);
            return true;
        }
        if (key == "cursor")
        {
            BuildCursorPage();
            return true;
        }
        if (key == "settings")
        {
            BuildSettingsPage();
            return true;
        }
        if (key == "startup")
        {
            var startupNavPerf = Stopwatch.StartNew();
            if (TryAttachStartupPageCache())
            {
                if (startupNavPerf.ElapsedMilliseconds >= 8)
                    LogService.Info("performance", $"STARTUP_NAV_PHASE cacheHit=true totalMs={startupNavPerf.ElapsedMilliseconds}");
                return true;
            }
            long cacheMs = startupNavPerf.ElapsedMilliseconds;
            await BuildStartupManagerAsync(token);
            ThrowIfNavigationStale(generation, token);
            long managerMs = startupNavPerf.ElapsedMilliseconds - cacheMs;
            int startupGeneration = generation;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (token.IsCancellationRequested || startupGeneration != _navigationGeneration || _section != "startup") return;
                BuildWindowsModernizerStartupPanel(token);
                CaptureStartupPageCache();
            });
            long modernizerMs = startupNavPerf.ElapsedMilliseconds - cacheMs - managerMs;
            CaptureStartupPageCache();
            long captureMs = startupNavPerf.ElapsedMilliseconds - cacheMs - managerMs - modernizerMs;
            if (startupNavPerf.ElapsedMilliseconds >= 10)
                LogService.Info("performance", $"STARTUP_NAV_PHASE cacheHit=false cacheMs={cacheMs} managerMs={managerMs} modernizerMs={modernizerMs} captureMs={captureMs} totalMs={startupNavPerf.ElapsedMilliseconds}");
            return true;
        }
        if (key == "usb")
        {
            await BuildUsbToolsAsync(token);
            return true;
        }
        if (key == "lianli")
        {
            if (TryAttachLianLiPageCache(token, generation))
                return true;
            await BuildLianLiPageAsync(token);
            return true;
        }
        if (key == "activity")
        {
            BuildActivityPage();
            return true;
        }
        if (key == "components")
        {
            string componentSub = _sub ?? "Služby";
            if (string.Equals(componentSub, "Služby", StringComparison.OrdinalIgnoreCase))
            {
                _tweaks = EmptyComponentTweaks;
                if (_componentsPageCacheStore != null && TryAttachComponentsPageCache("Služby", token))
                    return true;

                await BuildServiceManagerPageAsync(token);
                ThrowIfNavigationStale(generation, token);
                SafeTaskService.Forget(
                    CompleteDeferredServiceChromeAsync(generation, token),
                    "components",
                    "Deferred service chrome/cache");
                return true;
            }

            var componentPerf = Stopwatch.StartNew();
            string componentCacheKey = "components|" + componentSub;
            if (!_tweakCache.TryGetValue(componentCacheKey, out _tweaks))
                _tweakCache[componentCacheKey] = _tweaks = CatalogService.GetTweaks("components", componentSub);
            long catalogPhaseMs = componentPerf.ElapsedMilliseconds;

            if (TryAttachComponentsPageCache(componentSub, token))
            {
                if (componentPerf.ElapsedMilliseconds >= 8)
                    LogService.Info("performance", $"COMPONENT_NAV_PHASE sub={componentSub} cacheHit=true catalogMs={catalogPhaseMs} totalMs={componentPerf.ElapsedMilliseconds}");
                return true;
            }
            long cachePhaseMs = componentPerf.ElapsedMilliseconds - catalogPhaseMs;
            BuildComponentsContextActions();
            long contextPhaseMs = componentPerf.ElapsedMilliseconds - catalogPhaseMs - cachePhaseMs;
            long buildStart = componentPerf.ElapsedMilliseconds;
            if (componentSub == "Ovladače")
                await BuildDriverManagerPageAsync(token);
            else
                await BuildTaskManagerPageAsync(token);
            ThrowIfNavigationStale(generation, token);
            long buildPhaseMs = componentPerf.ElapsedMilliseconds - buildStart;

            long captureStart = componentPerf.ElapsedMilliseconds;
            CaptureComponentsPageCache(componentSub);
            long capturePhaseMs = componentPerf.ElapsedMilliseconds - captureStart;
            if (componentPerf.ElapsedMilliseconds >= 10)
                LogService.Info("performance",
                    $"COMPONENT_NAV_PHASE sub={componentSub} cacheHit=false catalogMs={catalogPhaseMs} cacheMs={cachePhaseMs} contextMs={contextPhaseMs} buildMs={buildPhaseMs} captureMs={capturePhaseMs} totalMs={componentPerf.ElapsedMilliseconds}");
            return true;
        }
        if (key == "ai") { await BuildAiPageAsync(token); return true; }
        if (key == "ai-runtime")
        {
            if (TryAttachAiRuntimePageCache()) return true;
            await BuildAiSystemRuntimePageAsync(token);
            CaptureAiRuntimePageCache();
            return true;
        }
        if (key == "defender") { await BuildDefenderPageAsync(token); return true; }
        if (key == "gpu")
        {
            long gpuStartMs = navPhase.ElapsedMilliseconds;
            const string gpuCacheKey = "gpu|";
            SynchronizeGpuDetectionGeneration();
            bool gpuStale = !_tweakCacheTime.TryGetValue(gpuCacheKey, out var gpuDetectedAt) ||
                DateTime.UtcNow - gpuDetectedAt > TimeSpan.FromSeconds(90);

            if (_tweakCache.TryGetValue(gpuCacheKey, out var cachedGpuTweaks))
                _tweaks = cachedGpuTweaks;
            else
                _tweaks = EmptyComponentTweaks;

            if (TryAttachGpuPageCache(token))
            {
                // Expired tweak detection is independent of the cached GPU page.
                // Keep its WinUI tree, and re-read states in the background.
                if (gpuStale)
                    SafeTaskService.Forget(
                        RunGpuDeferredStateAfterSettleAsync(gpuCacheKey, _tweaks.ToArray(), true, token, generation),
                        "gpu", "Refresh stale GPU tweaks without rebuilding page");
                return true;
            }
            if (gpuStale) InvalidateGpuPageCache();
            long gpuPrepareMs = navPhase.ElapsedMilliseconds;

            BuildGpuDriverCenter(token);
            long gpuBuildMs = navPhase.ElapsedMilliseconds;
            ThrowIfNavigationStale(generation, token);
            ScheduleGpuActions(token);
            SafeTaskService.Forget(
                CompleteGpuTweaksAfterFirstFrameAsync(gpuCacheKey, gpuStale, token, generation),
                "gpu",
                "Deferred GPU catalog + tweak UI");
            long gpuEndMs = navPhase.ElapsedMilliseconds;
            if (gpuEndMs - gpuStartMs >= 15 || gpuEndMs >= 35)
                LogService.Info("performance", $"GPU_NAV_DIAG preludeMs={gpuStartMs} prepareMs={gpuPrepareMs - gpuStartMs} buildMs={gpuBuildMs - gpuPrepareMs} deferredMs={gpuEndMs - gpuBuildMs} totalMs={gpuEndMs} stale={gpuStale}");
            return true;
        }
        return false;
    }
}

