using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> RunRecommendedDetectSmokeAsync(string[] cli)
    {
            try
            {
                string[] sections = { "system", "gpu", "memory", "storage", "network", "ui", "update", "privacy", "ai", "defender", "services", "drivers", "tasks" };
                var recommended = sections.SelectMany(x => CatalogService.GetTweaks(x))
                    .Where(x => x.Recommended)
                    .GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First())
                    .ToArray();

                var failures = new System.Collections.Generic.List<string>();
                var inactiveIds = new System.Collections.Generic.List<string>();
                int active = 0;
                foreach (var tweak in recommended)
                {
                    using var detectCts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(8));
                    try
                    {
                        bool current = await tweak.DetectAsync(detectCts.Token);
                        if (current) active++;
                        else inactiveIds.Add(tweak.Id);
                    }
                    catch (Exception ex)
                    {
                        failures.Add(tweak.Id + "=" + ex.GetType().Name + ":" + ex.Message);
                    }
                }

                if (failures.Count > 0)
                    throw new InvalidOperationException("Recommended detect failures: " + string.Join(" | ", failures.Take(20)));
                LogService.Info($"RECOMMENDED_DETECT_SMOKE_OK count={recommended.Length} active={active} inactive={recommended.Length - active}");
                if (inactiveIds.Count > 0)
                    LogService.Info("RECOMMENDED_DETECT_INACTIVE " + string.Join(",", inactiveIds));
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("RECOMMENDED_DETECT_SMOKE_FAIL", ex); Environment.Exit(73); }
            return true;
    }

    private async Task<bool> RunAuditSmokeAsync(string[] cli)
    {
            var originalUi = UiStateService.Load();
            var originalTheme = AppThemeService.LoadPreference();
            try
            {
            var (all, recommended, privacy) = RunAuditCatalogPhase();
            await RunAuditCleanerPhaseAsync(all, recommended, privacy, originalTheme);
            }
            catch (Exception ex) { LogService.Error("AUDIT_SMOKE_FAIL", ex); Environment.Exit(52); }
            finally { UiStateService.Save(originalUi); AppThemeService.SavePreference(originalTheme); }
            return true;
    }
}

