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

    internal async Task RunVisualCaptureSmokeAsyncPhase(string outputDir, bool originalTelemetryActive, AppThemePreference originalTheme, string originalSection, string? originalSub)
    {
        try
        {
            var themes = new[] { AppThemePreference.Light, AppThemePreference.Dark };
            var targets = new[] { "overview", "system", "privacy", "network", "settings", "power", "ai-runtime", "gpu", "startup", "storage", "defender" };
            foreach (var theme in themes)
            {
                await ChangeThemeAsync(theme);
                foreach (string section in targets)
                {
                    _sub = null;
                    await ShowSectionAsync(section);
                    _windowTelemetryActive = true; // Capture uses real telemetry without taking foreground input.
                    await WaitForVisualCaptureReadyAsync(theme, section);
                    if (section == "overview")
                    {
                        var subtitleBounds = PageSubtitle.TransformToVisual(HeaderCard).TransformBounds(
                            new Windows.Foundation.Rect(0, 0, PageSubtitle.ActualWidth, PageSubtitle.ActualHeight));
                        if (subtitleBounds.Bottom > HeaderCard.ActualHeight - 8)
                            throw new InvalidOperationException($"Overview subtitle clipped: theme={theme} bottom={subtitleBounds.Bottom:0.0} header={HeaderCard.ActualHeight:0.0}.");
                    }
                    string file = Path.Combine(outputDir, theme.ToString().ToLowerInvariant() + "-" + section + ".png");
                    await SaveVisualSnapshotAsync(file);
                    LogService.Info("visual-qa", "VISUAL_CAPTURE_OK " + file);
                }
                await CaptureStyledConfirmVisualAsync(theme, outputDir);
            }
        }
        finally
        {
            _sub = originalSub;
            await ChangeThemeAsync(originalTheme);
            await ShowSectionAsync(originalSection);
            _windowTelemetryActive = originalTelemetryActive;
        }
    }
}
