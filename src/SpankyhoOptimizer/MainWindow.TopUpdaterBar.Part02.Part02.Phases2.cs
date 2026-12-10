using System;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    internal async Task RunTopUpdaterPreviewSmokeAsyncPhase(bool captureScreenshots, string dir)
    {
        if (captureScreenshots)
        {
            Directory.CreateDirectory(dir);
            await SaveVisualSnapshotAsync(Path.Combine(dir, "top-updater-available.png"));
        }

        SetTopUpdaterProgressVisual(42, "Aktualizuji");
        await Task.Delay(180);
        if (captureScreenshots)
            await SaveVisualSnapshotAsync(Path.Combine(dir, "top-updater-progress-42.png"));

        SetTopUpdaterProgressVisual(90, "Aktualizuji");
        await Task.Delay(180);

        StartTopUpdaterRestartScramble();
        await Task.Delay(280);
        if (captureScreenshots)
            await SaveVisualSnapshotAsync(Path.Combine(dir, "top-updater-restarting.png"));

        if (_topUpdaterPill == null || _topUpdaterPill.Visibility != Visibility.Visible ||
            _topUpdaterPill.ActualWidth < 200 || _topUpdaterPill.ActualHeight < 24)
            throw new InvalidOperationException("Top updater pill did not render with expected geometry.");

        StopTopUpdaterScramble();
        LogService.Info("update", $"TOP_UPDATER_PREVIEW_SMOKE_OK size={_topUpdaterPill.ActualWidth:0}x{_topUpdaterPill.ActualHeight:0}");
    }
}
