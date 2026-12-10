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

    private async Task<bool> BuildSectionDispatchPhase3AsyncPhase(string key, CancellationToken token, int generation)
    {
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
        return false;
    }
}
