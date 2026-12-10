using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private (Models.TweakDefinition[] All, Models.TweakDefinition[] Recommended, System.Collections.Generic.List<Models.TweakDefinition> Privacy) RunAuditCatalogPhase()
    {
                if (CatalogService.Sections.Any(x => x.Key.Equals("vibrance", StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("Vibrance section still exists.");
                var system = CatalogService.GetTweaks("system");
                if (system.Any(x => x.Id.Equals("sys.startupdelay", StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("Startup Delay is still in System tweaks.");
                var privacy = CatalogService.GetTweaks("privacy");
                if (privacy.Any(x => x.Id.StartsWith("sec.", StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("Privacy still exposes sec.* hardening.");
                var sources = CatalogService.EnumerateTweakSources();
                string[] requiredSources =
                {
                    "system|", "gpu|", "memory|", "storage|", "network|",
                    "components|Služby", "components|Ovladače", "components|Task Scheduler",
                    "ui|", "update|", "privacy|", "ai|", "defender|"
                };
                var sourceKeys = sources
                    .Select(x => x.Section + "|" + (x.Sub ?? string.Empty))
                    .ToArray();
                var duplicateSourceKeys = sourceKeys
                    .GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
                    .Where(g => g.Count() > 1)
                    .Select(g => g.Key)
                    .ToArray();
                if (duplicateSourceKeys.Length > 0)
                    throw new InvalidOperationException("Duplicate tweak catalog sources: " + string.Join(",", duplicateSourceKeys));

                var missingSources = requiredSources
                    .Where(required => !sourceKeys.Contains(required, StringComparer.OrdinalIgnoreCase))
                    .ToArray();
                if (missingSources.Length > 0)
                    throw new InvalidOperationException("Required tweak catalog sources missing: " + string.Join(",", missingSources));

                var emptySources = sources
                    .Select(x => new { Source = x, Tweaks = CatalogService.GetTweaks(x.Section, x.Sub) })
                    .Where(x => x.Tweaks.Count == 0)
                    .Select(x => x.Source.Section + "|" + (x.Source.Sub ?? string.Empty))
                    .ToArray();
                if (emptySources.Length > 0)
                    throw new InvalidOperationException("Tweak catalog sources unexpectedly empty: " + string.Join(",", emptySources));

                var all = sources
                    .SelectMany(x => CatalogService.GetTweaks(x.Section, x.Sub))
                    .ToArray();
                var recommended = all.Where(x => x.Recommended).ToArray();

                var registryTweaks = all.Where(x =>
                        x.RegistryHive.HasValue &&
                        !string.IsNullOrWhiteSpace(x.RegistryPath) &&
                        !string.IsNullOrWhiteSpace(x.RegistryValueName))
                    .ToArray();
                var registryWithoutOriginalRevert = registryTweaks
                    .Where(x => !x.CanRestoreOriginal ||
                                !x.RevertMode.Equals("OriginalRegistryValue", StringComparison.OrdinalIgnoreCase))
                    .Select(x => x.Id)
                    .ToArray();
                if (registryWithoutOriginalRevert.Length > 0)
                    throw new InvalidOperationException("Registry tweaks without original-value revert: " +
                        string.Join(",", registryWithoutOriginalRevert));

                var nvidiaTelemetry = all.FirstOrDefault(x => x.Id.Equals("gt.privacy.nvtelemetry", StringComparison.OrdinalIgnoreCase));
                var intelTelemetry = all.FirstOrDefault(x => x.Id.Equals("gt.privacy.inteltelemetry", StringComparison.OrdinalIgnoreCase));
                if (nvidiaTelemetry == null || !nvidiaTelemetry.HardwareScope.Equals("nvidia", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("NVIDIA tweak compatibility scope missing.");
                if (intelTelemetry == null || !intelTelemetry.HardwareScope.Equals("intel", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Intel tweak compatibility scope missing.");
        return (all, recommended, privacy);
    }

    private async Task RunAuditCleanerPhaseAsync(Models.TweakDefinition[] all, Models.TweakDefinition[] recommended, System.Collections.Generic.List<Models.TweakDefinition> privacy, AppThemePreference originalTheme)
    {
                var cleanerScan = await StorageMaintenanceService.ScanSafeCleanupAsync();
                string[] requiredCleanerCategories = { "temp", "d3d", "nvidia", "amd" };
                var cleanerIds = cleanerScan.Categories.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (requiredCleanerCategories.Any(x => !cleanerIds.Contains(x)))
                    throw new InvalidOperationException("Cleaner scan categories are incomplete.");
                if (cleanerScan.TotalBytes != cleanerScan.Categories.Sum(x => x.Bytes))
                    throw new InvalidOperationException("Cleaner scan total does not match category sum.");

                var duplicateIds = all.GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
                    .Where(g => g.Count() > 1).Select(g => g.Key).ToArray();
                if (duplicateIds.Length > 0)
                    throw new InvalidOperationException("Duplicate tweak IDs: " + string.Join(",", duplicateIds));

                var unsafeRecommended = recommended.Where(x => x.Risk == Models.TweakRisk.Advanced).Select(x => x.Id).ToArray();
                if (unsafeRecommended.Length > 0)
                    throw new InvalidOperationException("Advanced Recommended: " + string.Join(",", unsafeRecommended));

                var registryConflicts = recommended
                    .Where(x => x.RegistryHive.HasValue && !string.IsNullOrWhiteSpace(x.RegistryPath) &&
                                !string.IsNullOrWhiteSpace(x.RegistryValueName) && x.RegistryEnabledValue.HasValue)
                    .GroupBy(x => $"{x.RegistryHive}|{x.RegistryPath}|{x.RegistryValueName}", StringComparer.OrdinalIgnoreCase)
                    .Where(g => g.Select(x => x.RegistryEnabledValue!.Value).Distinct().Count() > 1)
                    .Select(g => g.Key + " => " + string.Join("/", g.Select(x => x.Id + ":" + x.RegistryEnabledValue)))
                    .ToArray();
                if (registryConflicts.Length > 0)
                    throw new InvalidOperationException("Recommended registry conflicts: " + string.Join(" | ", registryConflicts));

                var recommendedIds = recommended.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var declaredConflicts = recommended
                    .Where(x => x.ConflictsWithTweaks.Any(recommendedIds.Contains))
                    .Select(x => x.Id + "<->" + string.Join(",", x.ConflictsWithTweaks.Where(recommendedIds.Contains)))
                    .ToArray();
                if (declaredConflicts.Length > 0)
                    throw new InvalidOperationException("Recommended declared conflicts: " + string.Join(" | ", declaredConflicts));

                var missingRequirements = recommended
                    .Where(x => x.RequiresTweaks.Any(req => !recommendedIds.Contains(req)))
                    .Select(x => x.Id + " requires " + string.Join(",", x.RequiresTweaks.Where(req => !recommendedIds.Contains(req))))
                    .ToArray();
                if (missingRequirements.Length > 0)
                    throw new InvalidOperationException("Recommended missing requirements: " + string.Join(" | ", missingRequirements));
                UiStateService.Save(new UiState("privacy", null, "Recommended", 123.0));
                var roundtrip = UiStateService.Load();
                if (roundtrip.Section != "privacy" || roundtrip.ViewMode != "Recommended" || Math.Abs(roundtrip.ScrollOffset - 123.0) > .01) throw new InvalidOperationException("UI state round-trip failed.");
                AppThemeService.SavePreference(AppThemePreference.Light);
                if (AppThemeService.LoadPreference() != AppThemePreference.Light || AppThemeService.ResolveDark(AppThemePreference.Light)) throw new InvalidOperationException("Light theme round-trip failed.");
                AppThemeService.SavePreference(AppThemePreference.Dark);
                if (AppThemeService.LoadPreference() != AppThemePreference.Dark || !AppThemeService.ResolveDark(AppThemePreference.Dark)) throw new InvalidOperationException("Dark theme round-trip failed.");
                LogService.Info($"AUDIT_SMOKE_OK sections={CatalogService.Sections.Count} auditedTweaks={all.Length} privacy={privacy.Count} defaultTheme={originalTheme}");
                Environment.Exit(0);
    }
}

