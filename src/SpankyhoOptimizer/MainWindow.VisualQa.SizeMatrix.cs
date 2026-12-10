using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Windowing;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using System.Runtime.InteropServices.WindowsRuntime;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    [GeneratedRegex(@"^[1-9]\d* packů", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex CursorPackCountRegex();

    internal async Task RunVisualSizeMatrixSmokeAsync()
    {
        var (appWindow, originalSize, originalSection, originalSub, failures, warnings, sizes, sections) = await RunVisualSizeMatrixSetupPhaseAsync();
        try
        {
            await RunVisualSizeMatrixLoopPhaseAsync(appWindow, sizes, sections, failures, warnings);
            if (UseGlassChrome && appWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
            {
                try
                {
                    presenter.Maximize();
                    await Task.Delay(120);
                    RootGrid.UpdateLayout();
                    UpdateRoundedGlassWindow();
                    if (NativeTitleBarService.HasCustomWindowRegion(_windowHandle))
                        throw new InvalidOperationException("Maximized glass frame clips the desktop or retains its rounded region.");
                }
                finally { presenter.Restore(); }
                await Task.Delay(120);
                RootGrid.UpdateLayout();
                VerifyRoundedGlassWindow();
                LogService.Info("visual-qa", "GLASS_MAXIMIZE_RESTORE_OK resizeEdges=4 regionRestored=true");
            }
            double scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
            LogService.Info("visual-qa",
                $"VISUAL_SIZE_MATRIX_OK sizes={sizes.Length} sections={sections.Length} scale={scale:0.###} warnings={warnings.Count}");
        }
        finally
        {
            appWindow.Resize(originalSize);
            _sub = originalSub;
            await ShowSectionAsync(originalSection);
        }
    }

    private async Task WaitForVisualCaptureReadyAsync(AppThemePreference theme, string section, bool requirePixelStability = true, bool requireSectionData = true)
    {
        string? previous = null;
        int stableSamples = 0;
        string lastReadiness = "not evaluated";

        for (int i = 0; i < 240; i++)
        {
            if (section == "overview") _windowTelemetryActive = true;
            bool themeReady =
                _themePreference == theme &&
                RootGrid.RequestedTheme == (_darkTheme ? ElementTheme.Dark : ElementTheme.Light);
            bool navReady =
                string.Equals(_section, section, StringComparison.OrdinalIgnoreCase) &&
                _loadCts?.IsCancellationRequested != true;
            bool shellReady = _mainTabsCompleted;
            bool heroReady =
                _heroDeferredCompleted && _heroImageFrame?.Child is Grid &&
                (section != "overview" || HeaderCard.Height >= 100);

            string visualText = CollectVisualText(ContentStack);
            bool overviewReady = !section.Equals("overview", StringComparison.OrdinalIgnoreCase) ||
                (_cpuGauge?.ValueText.Text is not (null or "\u2014") && _ramGauge?.ValueText.Text is not (null or "\u2014") && _overviewTelemetryGrid?.Children.Count == 6 && _gpuGauge?.StatusText.Text is not (null or "NA\u010c\u00cdT\u00c1M") && _diskGauge?.StatusText.Text is not (null or "NA\u010c\u00cdT\u00c1M") && _overviewMetricsHost?.Visibility == Visibility.Collapsed && _overviewInfoCardsGrid?.Children.Count == 3 && _overviewInfoFlyout == null && _overviewLiveHost?.Children.Count == 1 && _pageScroll.ActualHeight > 100);
            bool sectionReady = !requireSectionData || (overviewReady && (!section.Equals("network", StringComparison.OrdinalIgnoreCase) ||
                (!visualText.Contains("Zjišťuji aktivní připojení", StringComparison.OrdinalIgnoreCase) &&
                 !visualText.Contains("Načítám stav adaptéru", StringComparison.OrdinalIgnoreCase))));

            string signature = GetVisualStabilitySignature(RootGrid, out int pendingImages);
            lastReadiness = $"theme={themeReady} navigation={navReady} shell={shellReady} hero={heroReady} section={sectionReady} pendingImages={pendingImages} stableSamples={stableSamples}" +
                $" cpu={_cpuGauge?.ValueText.Text} ram={_ramGauge?.ValueText.Text} gpu={_gpuGauge?.StatusText.Text} disk={_diskGauge?.StatusText.Text}" +
                $" telemetry={_overviewTelemetryGrid?.Children.Count} metrics={_overviewMetricsHost?.Children.Count} live={_overviewLiveHost?.Children.Count} pageScroll={_pageScroll.ActualHeight:0}";
            if (themeReady && navReady && shellReady && heroReady && sectionReady && pendingImages == 0)
            {
                if (!requirePixelStability)
                {
                    if (++stableSamples >= 2)
                    {
                        await Task.Delay(80);
                        return;
                    }
                }
                else
                {
                    if (string.Equals(signature, previous, StringComparison.Ordinal))
                        stableSamples++;
                    else
                        stableSamples = 0;

                    if (stableSamples >= 2)
                    {
                        await Task.Delay(180);
                        return;
                    }
                }
            }
            else
            {
                stableSamples = 0;
            }

            previous = signature;
            await Task.Delay(50);
        }

        throw new InvalidOperationException(
            $"Visual capture did not stabilize theme={theme} section={section} signature={previous} readiness={lastReadiness}");
    }

    private static string GetVisualStabilitySignature(DependencyObject root, out int pendingImages)
    {
        int nodes = 0;
        int visible = 0;
        int images = 0;
        int imagesPending = 0;
        long geometry = 0;

        void Walk(DependencyObject node)
        {
            if (node is UIElement { Visibility: Visibility.Collapsed }) return;
            nodes++;
            if (node is FrameworkElement fe && fe.Visibility == Visibility.Visible)
            {
                visible++;
                geometry += (long)Math.Round(fe.ActualWidth / 2.0);
                geometry += ((long)Math.Round(fe.ActualHeight / 2.0)) << 10;
            }

            if (node is Image image)
            {
                images++;
                if (image.Source == null || image.ActualWidth <= 0 || image.ActualHeight <= 0)
                    imagesPending++;
            }

            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
                Walk(VisualTreeHelper.GetChild(node, i));
        }

        Walk(root);
        pendingImages = imagesPending;
        return $"{nodes}:{visible}:{images}:{geometry}:{(root as FrameworkElement)?.ActualWidth:0}:{(root as FrameworkElement)?.ActualHeight:0}";
    }


}
