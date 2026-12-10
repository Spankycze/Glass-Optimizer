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

        await WaitForVisualCaptureReadyAsyncPhase(theme, section, requirePixelStability, requireSectionData, previous, stableSamples, lastReadiness);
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