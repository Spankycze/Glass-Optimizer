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
    private void SetTopUpdaterProgressVisual(int percent, string statusText = "Aktualizuji")
    {
        if (_topUpdaterStatusText == null || _topUpdaterTrack == null || _topUpdaterRightText == null)
            return;

        _topUpdaterProgressPercent = Math.Clamp(percent, 0, 100);
        _topUpdaterStatusText.Text = statusText;
        _topUpdaterTrack.Visibility = Visibility.Visible;
        _topUpdaterRightText.Visibility = Visibility.Visible;
        _topUpdaterRightText.MinWidth = 34;
        _topUpdaterRightText.Text = $"{_topUpdaterProgressPercent}%";
        UpdateTopUpdaterFillWidth();
    }

    private void UpdateTopUpdaterFillWidth()
    {
        if (_topUpdaterTrack == null || _topUpdaterFill == null) return;
        double trackWidth = _topUpdaterTrack.ActualWidth;
        if (trackWidth <= 0) return;
        double targetWidth = Math.Round(trackWidth * (_topUpdaterProgressPercent / 100d));
        if (!MotionEnabled || App.IsSmokeUi || Math.Abs(_topUpdaterFill.Width - targetWidth) < 1)
        {
            _topUpdaterFillStoryboard?.Stop();
            _topUpdaterFill.Width = targetWidth;
            return;
        }

        _topUpdaterFillStoryboard?.Stop();
        var anim = new DoubleAnimation
        {
            To = targetWidth,
            Duration = new Duration(TimeSpan.FromMilliseconds(150)),
            EnableDependentAnimation = true,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(anim, _topUpdaterFill);
        Storyboard.SetTargetProperty(anim, "Width");
        var sb = new Storyboard();
        sb.Children.Add(anim);
        _topUpdaterFillStoryboard = sb;
        sb.Begin();
    }

    private void StartTopUpdaterRestartScramble()
    {
        if (_topUpdaterStatusText == null || _topUpdaterTrack == null || _topUpdaterRightText == null)
            return;

        StopTopUpdaterScramble();
        _topUpdaterRestarting = true;
        _topUpdaterScrambleStep = 0;
        _topUpdaterTrack.Visibility = Visibility.Collapsed;
        _topUpdaterRightText.Visibility = Visibility.Collapsed;

        const string target = "Restartuji...";
        const string glyphPool = "[#/$%@*+";
        _topUpdaterStatusText.Text = "[";

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(55) };
        timer.Tick += (_, _) =>
        {
            if (!_topUpdaterRestarting || _topUpdaterStatusText == null || _windowLifetimeCts.IsCancellationRequested)
            {
                StopTopUpdaterScramble();
                return;
            }

            _topUpdaterScrambleStep++;
            int revealed = Math.Min(target.Length, _topUpdaterScrambleStep);
            if (revealed >= target.Length)
            {
                _topUpdaterStatusText.Text = target;
                StopTopUpdaterScramble();
                return;
            }

            char scrambleChar = glyphPool[_topUpdaterScrambleStep % glyphPool.Length];
            _topUpdaterStatusText.Text = target[..revealed] + scrambleChar;
        };
        _topUpdaterScrambleTimer = timer;
        timer.Start();
    }

    private void StopTopUpdaterScramble()
    {
        if (_topUpdaterScrambleTimer != null)
        {
            _topUpdaterScrambleTimer.Stop();
            _topUpdaterScrambleTimer = null;
        }
    }

    private async Task StartTopUpdaterInstallAsync(AppUpdateManifest manifest)
    {
        if (_topUpdaterBusy) return;

        using var updateMutex = new Mutex(false, @"Local\GlassOptimizerAutomaticUpdatePopup");
        bool ownsMutex;
        try { ownsMutex = updateMutex.WaitOne(TimeSpan.Zero); }
        catch (AbandonedMutexException) { ownsMutex = true; }
        if (!ownsMutex) return;

        _topUpdaterBusy = true;
        CancellationToken token = _windowLifetimeCts.Token;
        try
        {
            SetTopUpdaterProgressVisual(0, "Aktualizuji");
            if (_topUpdaterPill != null)
                ToolTipService.SetToolTip(_topUpdaterPill, $"Stahuji a ověřuji Glass Optimizer {RuntimeVersionInfo.PublicVersion(manifest.Version)}…");

            var downloadProgress = new Progress<AppUpdateDownloadProgress>(p =>
            {
                int mapped = p.Percent < 0 ? 4 : Math.Clamp(p.Percent * 85 / 100, 0, 85);
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (_topUpdaterBusy && !_topUpdaterRestarting)
                        SetTopUpdaterProgressVisual(mapped, "Aktualizuji");
                });
            });

            string installerPath = await AppUpdateService.DownloadAsync(manifest, downloadProgress, token);
            token.ThrowIfCancellationRequested();

            SetTopUpdaterProgressVisual(90, "Aktualizuji");
            using var installer = AppUpdateService.LaunchInstallerForUpdate(
                installerPath, manifest.Sha256, silent: true, Environment.ProcessId);

            SetTopUpdaterProgressVisual(97, "Aktualizuji");
            await Task.Delay(250, token);
            StartTopUpdaterRestartScramble();

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(30));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
            try
            {
                await installer.WaitForExitAsync(linked.Token);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                try { installer.Kill(entireProcessTree: true); } catch { }
                throw new TimeoutException("Instalátor nedokončil práci do 30 minut.");
            }

            if (!AppUpdateService.IsSuccessfulInstallerExitCode(installer.ExitCode))
                throw new InvalidOperationException($"Instalace aktualizace selhala ({installer.ExitCode}).");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            StopTopUpdaterScramble();
        }
        catch (Exception ex)
        {
            LogService.Error("update", "Top updater bar install failed", ex);
            StopTopUpdaterScramble();
            _topUpdaterRestarting = false;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_topUpdaterStatusText != null && _topUpdaterTrack != null && _topUpdaterRightText != null && _topUpdaterPill != null)
                {
                    _topUpdaterStatusText.Text = "Chyba aktualizace";
                    _topUpdaterTrack.Visibility = Visibility.Collapsed;
                    _topUpdaterRightText.Visibility = Visibility.Visible;
                    _topUpdaterRightText.MinWidth = 0;
                    _topUpdaterRightText.Text = "Znovu";
                    ToolTipService.SetToolTip(_topUpdaterPill, "Aktualizace selhala: " + ex.Message + "\nKliknutím zkusíš znovu.");
                }
            });
        }
        finally
        {
            _topUpdaterBusy = false;
            updateMutex.ReleaseMutex();
        }
    }

    private RectInt32? TryGetTopUpdaterPassthroughRect(double scale)
    {
        if (_topUpdaterPill == null || _topUpdaterPill.Visibility != Visibility.Visible ||
            _topUpdaterPill.ActualWidth <= 1 || _topUpdaterPill.ActualHeight <= 1 ||
            RootGrid.XamlRoot == null)
            return null;

        try
        {
            var transform = _topUpdaterPill.TransformToVisual(RootGrid);
            var origin = transform.TransformPoint(new Windows.Foundation.Point(0, 0));
            return new RectInt32
            {
                X = Math.Max(0, (int)Math.Floor(origin.X * scale)),
                Y = Math.Max(0, (int)Math.Floor(origin.Y * scale)),
                Width = Math.Max(1, (int)Math.Ceiling(_topUpdaterPill.ActualWidth * scale)),
                Height = Math.Max(1, (int)Math.Ceiling(_topUpdaterPill.ActualHeight * scale))
            };
        }
        catch
        {
            return null;
        }
    }

    private void ScheduleTopUpdaterPassthroughRefresh()
    {
        if (!_customTitleBarPrimed || _windowLifetimeCts.IsCancellationRequested) return;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
        {
            if (!_windowLifetimeCts.IsCancellationRequested)
                UpdateTopUpdaterPassthroughRegion();
        });
    }

    internal async Task RunTopUpdaterPreviewSmokeAsync(bool captureScreenshots = false)
    {
        var fakeManifest = new AppUpdateManifest(
            "17.269.0",
            "https://github.com/Spankycze/Glass-Optimizer/releases/download/v17.269.0/Glass_Optimizer_Setup_Compact.exe",
            new string('0', 64),
            "Vizuální náhled horního dot-matrix updateru.");

        for (int i = 0; i < 40 && (AppTitleBar.ColumnDefinitions.Count < 2 || RootGrid.ActualWidth < 50); i++)
            await Task.Delay(25);

        ShowTopUpdaterPill(fakeManifest);
        await Task.Delay(220);

        string dir = Path.Combine(LogService.Root, "visual-current");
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
