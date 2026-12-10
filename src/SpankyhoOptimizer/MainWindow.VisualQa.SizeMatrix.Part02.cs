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
    internal async Task RunCommunityCursorLayoutSmokeAsync()
    {
        var appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(_windowHandle));
        var originalSize = appWindow.Size;
        string originalSection = _section;
        string? originalSub = _sub;
        var originalTheme = _themePreference;
        string output = Environment.GetEnvironmentVariable("SPANKY_CURSOR_VISUAL_DIR") ?? Path.Combine(LogService.Root, "community-cursor-visual");
        try
        {
            await RunCommunityCursorLayoutTryPhaseAsync(appWindow, output);
        }
        finally
        {
            _closeCommunityCursorDialog?.Invoke();
            appWindow.Resize(originalSize);
            await ChangeThemeAsync(originalTheme);
            _sub = originalSub;
            await ShowSectionAsync(originalSection);
        }
    }

    internal async Task RunVisualCaptureSmokeAsync()
    {
        string outputDir = Environment.GetEnvironmentVariable("SPANKY_VISUAL_DIR") ?? "";
        if (string.IsNullOrWhiteSpace(outputDir))
            outputDir = Path.Combine(LogService.Root, "visual-current");

        Directory.CreateDirectory(outputDir);
        foreach (string old in Directory.EnumerateFiles(outputDir, "*.png"))
            File.Delete(old);
        bool originalTelemetryActive = _windowTelemetryActive;
        if (_liveMetricsCts == null) StartLiveMetricsLoop();
        var originalTheme = _themePreference;
        string originalSection = _section;
        string? originalSub = _sub;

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

    private async Task CaptureStyledConfirmVisualAsync(AppThemePreference theme, string outputDir)
    {
        await ShowSectionAsync("overview");
        await ValidateChangelogRefreshSmokeAsync();
        await ValidateRamTelemetrySmokeAsync();
        var dialogTask = ShowStyledConfirmAsync("Potvrdit zm\u011bny",
            "Vybran\u00e9 zm\u011bny jsou p\u0159ipraven\u00e9 k pou\u017eit\u00ed. Stav aplikace se po dokon\u010den\u00ed znovu ov\u011b\u0159\u00ed.",
            "Pou\u017e\u00edt", "Zru\u0161it");
        await Task.Delay(250);
        await SaveVisualSnapshotAsync(Path.Combine(outputDir, theme.ToString().ToLowerInvariant() + "-dialog.png"));
        Button? close = null;
        void FindClose(DependencyObject node)
        {
            if (node is Button b && AutomationProperties.GetName(b) is "Zav\u0159\u00edt" or "Zav\u0159\u00edt dialog") close = b;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) FindClose(VisualTreeHelper.GetChild(node, i));
        }
        FindClose(RootGrid);
        if (close == null) throw new InvalidOperationException("Confirmation close button missing.");
        var peer = new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(close);
        var invoke = (Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke);
        invoke.Invoke();
        if (await dialogTask.WaitAsync(TimeSpan.FromSeconds(3)))
            throw new InvalidOperationException("Visual confirmation smoke must cancel without applying.");
        LogService.Info("visual-qa", "VISUAL_DIALOG_CAPTURE_OK theme=" + theme + " canceled=true");
    }

    private Task SaveVisualSnapshotAsync(string path) => SaveVisualSnapshotAsync(RootGrid, path);

    private async Task SaveVisualSnapshotAsync(UIElement element, string path)
    {
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(element);
        var buffer = await bitmap.GetPixelsAsync();
        byte[] pixels = buffer.ToArray();

        string dir = Path.GetDirectoryName(path) ?? AppContext.BaseDirectory;
        string name = Path.GetFileName(path);
        StorageFolder folder = await StorageFolder.GetFolderFromPathAsync(dir);
        StorageFile file = await folder.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
        using IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.ReadWrite);
        BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            (uint)bitmap.PixelWidth,
            (uint)bitmap.PixelHeight,
            96,
            96,
            pixels);
        await encoder.FlushAsync();
    }

    private static string Short(string value)
    {
        string oneLine = value.Replace("\r", " ").Replace("\n", " ").Trim();
        return oneLine.Length <= 72 ? oneLine : oneLine[..69] + "...";
    }
}
