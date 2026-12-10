using System;
using System.Collections.Generic;
using System.Linq;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void TrimInactiveHeavyPageCachesPhase(string targetSection,
        int maxPages = UiPageCacheBudgetPolicy.MaxHeavyPages,
        int maxEvictions = UiPageCacheBudgetPolicy.MaxEvictionsPerNavigation)
    {
        // Keep cached WinUI page trees within the existing pressure budget.
        var retained = new List<UiPageCacheBudgetEntry>(20);
        void Add(bool exists, string section, DateTime usedAt)
        {
            if (exists) retained.Add(new UiPageCacheBudgetEntry(section, usedAt));
        }
        Add(_overviewPageCache != null, "overview", _overviewPageCacheUsedAt);
        Add(_systemPageCache != null, "system", _systemPageCacheUsedAt);
        Add(_privacyPageCache != null, "privacy", _privacyPageCacheUsedAt);
        Add(_uiPageCache != null, "ui", _uiPageCacheUsedAt);
        Add(_themesPageCache != null, "themes", _themesPageCacheAtUtc);
        Add(_settingsPageCache != null, "settings", _settingsPageCacheAt);
        Add(_restorePageCache != null, "restore", _restorePageCacheUsedAt);
        Add(_powerPageCache != null, "power", _powerPageCacheAt);
        Add(_gpuPageCache != null, "gpu", _gpuPageCacheUsedAt);
        Add(_storagePageCache != null, "storage", _storagePageCacheUsedAt);
        Add(_networkPageCache != null, "network", _networkPageCacheUsedAt);
        Add(_fixerPageCache != null, "fixer", _fixerDynamicAt);
        Add(_defenderPageCache != null, "defender", _defenderPageCacheAt);
        Add(_debloatPageCache != null, "debloat", _debloatPageCacheAt);
        Add(_startupPageCache != null, "startup", _startupPageCacheAt);
        Add(_aiPageCache != null, "ai", _aiPageCacheAt);
        Add(_updatePageCache != null, "update", _updatePageCacheUsedAt);
        Add(_spicetifyPageCache != null, "spicetify", _spicetifyPageCacheAt);
        Add(_lianLiPageCache != null, "lianli", _lianLiPageCacheUsedAt);

        foreach (string section in UiPageCacheBudgetPolicy.SelectEvictions(
                     retained, _section, targetSection, maxPages, maxEvictions))
        {
            // These caches contain detached UI elements only: never evict
            // the currently mounted or imminently reattached page.
            switch (section)
            {
                case "overview": InvalidateOverviewPageCache(); break;
                case "system": InvalidateSystemPageCache(); break;
                case "privacy": InvalidatePrivacyPageCache(); break;
                case "ui": InvalidateUiPageCache(); break;
                case "themes": InvalidateThemesPageCache(); break;
                case "settings": InvalidateSettingsPageCache(); break;
                case "restore": InvalidateRestorePageCache(); break;
                case "power": InvalidatePowerPageCache(); break;
                case "gpu": InvalidateGpuPageCache(includeStaticShell: true); break;
                case "storage": InvalidateStoragePageCache(includeStaticShell: true); break;
                case "network": InvalidateNetworkPageCache(); break;
                case "fixer": InvalidateFixerPageCache(); break;
                case "defender": InvalidateDefenderPageCache(includeStaticShell: true); break;
                case "debloat": InvalidateDebloatPageCache(); break;
                case "startup": InvalidateStartupPageCache(); break;
                case "ai": InvalidateAiPageCache(); break;
                case "update": InvalidateUpdatePageCache(); break;
                case "spicetify": InvalidateSpicetifyPageCache(); break;
                case "lianli": InvalidateLianLiPageCache(); break;
            }
        }
    }
}

