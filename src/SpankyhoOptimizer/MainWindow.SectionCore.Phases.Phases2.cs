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

    private bool ShowSectionShellTailPhase(string key, Stopwatch navPhase, long cleanupMs, long stateMs, long clearMs, long catalogMs, long selectionMs, SectionDefinition sectionDefinition, Visibility targetHeroVisibility)
    {
        if (_heroDeferredCompleted && HeroTextPanel.Visibility != targetHeroVisibility)
            HeroTextPanel.Visibility = targetHeroVisibility;
        long heroMs = navPhase.ElapsedMilliseconds;
        double targetHeaderHeight = CalculateSectionHeroHeight(
            key,
            RootGrid.ActualWidth > 1 ? RootGrid.ActualWidth : StartupClientWidth);
        // The navigation selection changed SubNav visibility. Apply the final layout once,
        // including the target hero height; the previous flow could do two full passes.
        UpdateRowlessShellGeometry(heroHeightOverride: targetHeaderHeight);
        long headerSizeMs = navPhase.ElapsedMilliseconds;
        string heroTitle = key == "overview" ? "P\u0159ehled" : sectionDefinition.Title;
        string heroSubtitle = key == "overview"
            ? "Hardware, \u017eiv\u00e9 vyu\u017eit\u00ed a stav syst\u00e9mu"
            : sectionDefinition.Subtitle;
        if (_heroDeferredCompleted)
        {
            if (!string.Equals(PageTitle.Text, heroTitle, StringComparison.Ordinal))
                PageTitle.Text = heroTitle;
            if (!string.Equals(PageSubtitle.Text, heroSubtitle, StringComparison.Ordinal))
                PageSubtitle.Text = heroSubtitle;
        }
        long shellMs = navPhase.ElapsedMilliseconds;
        long shellOnlyMs = shellMs - cleanupMs;
        // Keep detailed shell telemetry for genuinely slow navigation only.
        // System used to log every navigation (including 0 ms hot-path soaks), creating
        // avoidable queue/string/disk pressure exactly while measuring navigation.
        if (cleanupMs >= 15 || shellOnlyMs >= 15)
        {
            LogService.Info("performance", $"NAV_PHASE section={key} cleanupMs={cleanupMs} shellMs={shellOnlyMs}");
            LogService.Info("performance",
                $"NAV_SHELL_PHASE section={key} stateMs={stateMs - cleanupMs} clearMs={clearMs - stateMs} catalogMs={catalogMs - clearMs} selectionMs={selectionMs - catalogMs} heroMs={heroMs - selectionMs} headerSizeMs={headerSizeMs - heroMs} textMs={shellMs - headerSizeMs}");
        }
        if (CrashLoopGuardService.SafeMode && !IsSafeModeAllowedSection(key))
        {
            BuildCrashSafeModePage();
            return true;
        }
        return false;
    }
}

