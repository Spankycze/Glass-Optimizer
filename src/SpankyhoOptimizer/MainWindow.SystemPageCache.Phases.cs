using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void ScheduleSystemVirtualCardsTurn(StackPanel host, int generation, CancellationToken token)
    {
            if (ReferenceEquals(_systemVirtualQueuedHost, host))
                _systemVirtualQueuedHost = null;
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "system" ||
                !ReferenceEquals(_systemVirtualHost, host) ||
                host.Children.Count > 0)
            {
                // A rejected/stale turn must not clobber the timing of a newer
                // navigation that already queued its own build.
                if (_systemVirtualQueuedHost == null)
                    _systemDeferredQueuedTimestamp = 0;
                return;
            }

            _systemDeferredDispatchTurns++;
            long turnStartTs = System.Diagnostics.Stopwatch.GetTimestamp();

            // Navigation intentionally does not attach this empty host. Do
            // the native XAML tree insertion in this deferred turn immediately
            // before deferred resources/cards, under the same identity and
            // cancellation checks used for subsequent cache capture.
            if (!ContentStack.Children.Contains(host))
                ContentStack.Children.Add(host);

            // Cold first System visit has no warmed templates yet. Warm the
            // cheap template/icon set in this turn, then re-queue the heavy
            // catalog + 26-group card build into its own turn. Keeping those
            // two stages separate avoids one long callback that would block
            // the shell work interleaved right after startup.
            if (!_virtualTweakResourcesPrewarmed)
            {
                var resourceSw = System.Diagnostics.Stopwatch.StartNew();
                PrewarmVirtualTweakResources();
                _virtualTweakResourcesPrewarmed = true;
                LogService.Info("performance",
                    $"SYSTEM_RESOURCE_DEFERRED_PREWARM ms={resourceSw.ElapsedMilliseconds}");
                ScheduleSystemVirtualCards(token);
                return;
            }

            // First-ever System page has no catalog yet. The navigation
            // attaches an empty host immediately and leaves the definition
            // factory for THIS already deferred UI turn, eliminating cold
            // CatalogService type initialization from the first-paint gate.
            // No registry, driver or user setting is read or changed here.
            bool materializedCatalog = false;
            if (ReferenceEquals(_tweaks, EmptyComponentTweaks) &&
                !_tweakCache.ContainsKey("system|"))
            {
                try
                {
                    var definitions = CatalogService.GetTweaks("system");
                    if (token.IsCancellationRequested || generation != _navigationGeneration ||
                        _section != "system" || !ReferenceEquals(_systemVirtualHost, host))
                        return;
                    _tweakCache["system|"] = definitions;
                    _tweaks = GlassSystemTweaks(definitions);
                    materializedCatalog = true;
                }
                catch (Exception ex)
                {
                    LogService.Error("Deferred System catalog materialization failed", ex);
                    return;
                }
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            BuildVirtualTweakCards(_systemVirtualHost);
            _systemDeferredAtRootBuild = GetDeferredVirtualGroupCount("system");
            CaptureSystemPageCache();
            long readyTs = System.Diagnostics.Stopwatch.GetTimestamp();
            _systemDeferredReadyTimestamp = readyTs;
            long queueWaitMs = _systemDeferredQueuedTimestamp == 0
                ? -1
                : (long)System.Diagnostics.Stopwatch.GetElapsedTime(_systemDeferredQueuedTimestamp, turnStartTs).TotalMilliseconds;
            long totalReadyMs = _systemDeferredQueuedTimestamp == 0
                ? -1
                : (long)System.Diagnostics.Stopwatch.GetElapsedTime(_systemDeferredQueuedTimestamp, readyTs).TotalMilliseconds;
            _systemDeferredQueuedTimestamp = 0;
            if (materializedCatalog)
            {
                const string systemCacheKey = "system|";
                bool stale = !_tweakCacheTime.TryGetValue(systemCacheKey, out var detectedAt) ||
                    DateTime.UtcNow - detectedAt > TimeSpan.FromSeconds(90);
                ScheduleRenderFirstBackground("system", systemCacheKey, _tweaks.ToArray(), stale, token);
            }
            LogService.Info("performance",
                $"SYSTEM_VIRTUAL_DEFERRED_ROOT ms={sw.ElapsedMilliseconds} deferred={_systemDeferredAtRootBuild} catalogDeferred={materializedCatalog} turns={_systemDeferredDispatchTurns} queueWaitMs={queueWaitMs} totalReadyMs={totalReadyMs}");
    }
}

