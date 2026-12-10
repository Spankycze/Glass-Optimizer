using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task ChangeThemeAsyncPhase(AppThemePreference preference)
    {
        _darkTheme = AppThemeService.ResolveDark(preference);
        NativeTitleBarService.ApplyClassBackground(_windowHandle, _darkTheme);
        _themePalette = AppThemeEngine.Resolve(preference, _darkTheme);
        ResetThemeBrushCaches();
        ApplyThemeResources();
        // Palette transitions are kept for internal visual regression only.
        // The production UI uses fixed Dark Glass; never persist test palettes
        // or rewrite the user's old theme setting during a QA run.
        string current = _section;
        _subSelectorCache.Clear();

        // BuildShell creates a brand-new titlebar tree. Never carry primed/content references
        // from the previous theme into the replacement shell.
        _customTitleBarPrimed = false;
        System.Threading.Volatile.Write(ref _startupTitlebarThemeCompleted, false);
        _titleBarLogoImage = null;

        RunWithOverviewPalette(() =>
        {
            BuildShell();
            CompleteDeferredMainTabs();
            ActivateCustomTitleBarNow();
            // Finish the replacement header before navigation restores the section palette.
            CompleteDeferredTitleBarVisuals();
        });
        UpdateDirtyState();
        try { ApplyWindowTitleBarTheme(); }
        catch (System.Exception ex) { LogService.Error("theme", "Titlebar refresh after theme change", ex); }
        await ShowSectionAsync(current);
    }
}
