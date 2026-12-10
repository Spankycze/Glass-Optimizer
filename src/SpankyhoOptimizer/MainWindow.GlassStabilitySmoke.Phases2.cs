using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinRT;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task CheckGlassAcrylicInventoryCases(List<object> results, List<string> failures)
    {
        await GlassSmokeCheck(results, failures, "native-acrylic-surface-inventory", async () =>
        {
            // The first Overview template can still be connecting its native
            // backdrop targets when a release smoke starts immediately after
            // Window.Activate. Wait for actual Loaded states without sleeping
            // on the WinUI dispatcher, and keep the original >=6 requirement.
            // This is strictly an explicit smoke path, never production polling.
            var layers = new List<SystemBackdropElement>();
            var readiness = System.Diagnostics.Stopwatch.StartNew();
            int active;
            while (true)
            {
                layers.Clear();
                CollectBackdropElements(RootGrid, layers);
                active = 0;
                foreach (var element in layers)
                    if (element.IsLoaded && element.SystemBackdrop is OptimizerGlassBackdrop)
                        active++;
                if (!(UseGlassChrome && _section == "overview") || active >= 6 ||
                    readiness.Elapsed >= TimeSpan.FromSeconds(2))
                    break;
                await Task.Delay(60);
            }
            if (UseGlassChrome && _section == "overview" && active < 6)
                throw new InvalidOperationException(
                    $"Only {active} active native glass layers on Overview (expected at least six), " +
                    $"total={layers.Count}, rootLoaded={RootGrid.IsLoaded}, waitedMs={readiness.ElapsedMilliseconds}.");
            SpankyhoOptimizer.Services.LogService.Info("performance",
                $"GLASS_NATIVE_SURFACE_INVENTORY section={_section} active={active} total={layers.Count} waitMs={readiness.ElapsedMilliseconds}");
        });
        await GlassSmokeCheck(results, failures, "legacy-telemetry-clip-retained-across-resize", () =>
        {
            var card = BuildBlackTelemetryCard("CPU", "Test", ReferenceCpuAccent(), out var refs);
            card.Width = 280;
            card.Height = 240;
            RootGrid.Children.Add(card);
            try
            {
                RootGrid.UpdateLayout();
                var clip = refs.SparkHost.Clip as RectangleGeometry
                    ?? throw new InvalidOperationException("Telemetry card has no native clip geometry.");
                double firstWidth = clip.Rect.Width;
                card.Width = 330;
                RootGrid.UpdateLayout();
                if (!ReferenceEquals(clip, refs.SparkHost.Clip))
                    throw new InvalidOperationException("Canvas clip resource was replaced on resize.");
                if (clip.Rect.Width < firstWidth + 10)
                    throw new InvalidOperationException("Retained canvas clip did not adapt to width.");
            }
            finally { RootGrid.Children.Remove(card); }
            return Task.CompletedTask;
        });
    }

    private async Task CheckGlassTitlebarCases(List<object> results, List<string> failures)
    {
        await GlassSmokeCheck(results, failures, "native-titlebar-colors-idempotent-across-focus", () =>
        {
            // Explicit-only native HWND test: unchanged focus/theme must not
            // send the same 12 WinRT property writes to DWM twice. A forced
            // palette-cache miss must still reapply everything correctly.
            ApplyWindowTitleBarTheme();
            int applied = _nativeCaptionColorApplyCount;
            int skipped = _nativeCaptionColorSkipCount;
            ApplyWindowTitleBarTheme();
            if (_nativeCaptionColorApplyCount != applied ||
                _nativeCaptionColorSkipCount != skipped + 1)
                throw new InvalidOperationException(
                    "Unchanged native caption palette was resent to DWM.");
            _appliedNativeCaptionColors = null;
            ApplyWindowTitleBarTheme();
            if (_nativeCaptionColorApplyCount != applied + 1 ||
                _cachedCaptionTitleBar?.ExtendsContentIntoTitleBar != true)
                throw new InvalidOperationException(
                    "A changed native caption palette did not reapply.");
            VerifyHeroDragRegions();
            int sourceAcquisitions = _heroDragPointerSourceAcquireCount;
            // Force a native region rewrite without changing the HWND. This
            // exercises the reuse path that matters during live resize/DPI.
            _heroDragSignature = null;
            UpdateHeroDragRegions();
            VerifyHeroDragRegions();
            UpdateHeroDragRegions();
            if (sourceAcquisitions != 1 ||
                _heroDragPointerSourceAcquireCount != sourceAcquisitions)
                throw new InvalidOperationException(
                    $"Stable HWND should acquire one native caption pointer source, observed {_heroDragPointerSourceAcquireCount}.");
            return Task.CompletedTask;
        });
    }

    private async Task CheckGlassPopupLifecycleCases(List<object> results, List<string> failures)
    {
        await GlassSmokeCheck(results, failures, "main-acrylic-retains-active-state", () => VerifyAcrylicFocusTransitionAsync(this));
        var popup = new DesktopUpdateNotificationWindow("Test", "Focus lifecycle", "Smoke", "No download occurs.",
            (_, _) => Task.FromResult(new DesktopUpdateCompletion("Ready", "Close")));
        try
        {
            if (popup.SystemBackdrop != null)
                throw new InvalidOperationException("Updater popup still owns a system backdrop.");
            popup.ShowWithoutActivation();
            await Task.Delay(120);
            await GlassSmokeCheck(results, failures, "popup-opaque-surface-remains-opaque", () =>
            {
                if (popup.Content is not Grid root || root.Background is not SolidColorBrush rootBrush || rootBrush.Color.A != 255)
                    throw new InvalidOperationException("Updater root became transparent.");
                if (root.Children.Count == 0 || root.Children[0] is not Border card ||
                    card.Background is not SolidColorBrush cardBrush || cardBrush.Color.A != 255)
                    throw new InvalidOperationException("Updater card became transparent.");
                return Task.CompletedTask;
            });
        }
        finally { popup.Close(); }
        await GlassSmokeCheck(results, failures, "closed-popup-ignores-late-completion", VerifyClosedPopupCompletionAsync);
        await RunGlassContinuationChecksAsync((name, action) => GlassSmokeCheck(results, failures, name, action));
        await GlassSmokeCheck(results, failures, "popup-retry-rejects-stale-progress", () => VerifyPopupRetryProgressAsync(false));
        await GlassSmokeCheck(results, failures, "popup-retry-resets-filled-track", () => VerifyPopupRetryProgressAsync(true));
        await GlassSmokeCheck(results, failures, "popup-has-no-native-frame-bits", () => VerifyPopupNativeFrame735Async(false));
        await GlassSmokeCheck(results, failures, "popup-fixed-size-has-no-resize-grip", () => VerifyPopupNativeFrame735Async(true));
        await GlassSmokeCheck(results, failures, "closed-popup-wrappers-survive-collection", async () =>
        {
            // Explicit test only. Leave XAML responsive while finalizers run.
            await Task.Run(() => { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); });
            await Task.Delay(80);
        });
    }
}

