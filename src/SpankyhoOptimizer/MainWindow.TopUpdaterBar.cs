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
    private const double TopUpdaterPillWidth = 264d;
    private const double TopUpdaterPillHeightGlass = 30d;
    private const double TopUpdaterPillHeightCompact = 28d;

    private static readonly Windows.UI.Color TopUpdaterTextColor = Windows.UI.Color.FromArgb(255, 234, 252, 241);
    private static readonly Windows.UI.Color TopUpdaterAccentTextColor = Windows.UI.Color.FromArgb(255, 111, 240, 162);
    private static readonly Windows.UI.Color TopUpdaterBorderColor = Windows.UI.Color.FromArgb(148, 91, 226, 138);
    private static readonly Windows.UI.Color TopUpdaterTrackColor = Windows.UI.Color.FromArgb(150, 7, 19, 14);
    private static readonly Windows.UI.Color TopUpdaterTrackBorderColor = Windows.UI.Color.FromArgb(72, 111, 240, 162);
    private static readonly Windows.UI.Color TopUpdaterFillStartColor = Windows.UI.Color.FromArgb(255, 52, 211, 122);
    private static readonly Windows.UI.Color TopUpdaterFillEndColor = Windows.UI.Color.FromArgb(255, 110, 244, 166);

    private AppUpdateManifest? _availableAppUpdateManifest;
    private Border? _topUpdaterPill;
    private Border? _topUpdaterHoverLayer;
    private TextBlock? _topUpdaterStatusText;
    private Border? _topUpdaterTrack;
    private Border? _topUpdaterFill;
    private TextBlock? _topUpdaterRightText;
    private WriteableBitmap? _topUpdaterMatrixBitmap;
    private DispatcherTimer? _topUpdaterScrambleTimer;
    private Storyboard? _topUpdaterFillStoryboard;
    private int _topUpdaterProgressPercent;
    private bool _topUpdaterBusy;
    private bool _topUpdaterRestarting;
    private int _topUpdaterScrambleStep;

    private static WriteableBitmap BuildTopUpdaterMatrixBitmap()
    {
        // 2x HiDPI tmavý skleněný dot-matrix pro sladění s Dark Glass UI:
        // hluboký smaragdový základ + jemná 3x3 DIP pixelová mřížka.
        const int width = 528;
        const int height = 60;
        var bitmap = new WriteableBitmap(width, height);
        byte[] pixels = new byte[width * height * 4];

        for (int y = 0; y < height; y++)
        {
            bool yGap = (y % 6) >= 4;
            int rowOffset = y * width * 4;
            for (int x = 0; x < width; x++)
            {
                bool isGap = yGap || (x % 6) >= 4;
                int offset = rowOffset + (x * 4);
                if (isGap)
                {
                    // Jemná smaragdová mřížka (#1A4D36, premultiplied A=228)
                    pixels[offset] = 48;
                    pixels[offset + 1] = 69;
                    pixels[offset + 2] = 23;
                    pixels[offset + 3] = 228;
                }
                else
                {
                    // Hluboká tmavá skleněná buňka (#0E2C20, premultiplied A=228)
                    pixels[offset] = 29;
                    pixels[offset + 1] = 40;
                    pixels[offset + 2] = 13;
                    pixels[offset + 3] = 228;
                }
            }
        }

        using Stream stream = bitmap.PixelBuffer.AsStream();
        stream.Write(pixels, 0, pixels.Length);
        bitmap.Invalidate();
        return bitmap;
    }

    private void ShowTopUpdaterPill(AppUpdateManifest manifest)
    {
        _availableAppUpdateManifest = manifest;
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => ShowTopUpdaterPill(manifest));
            return;
        }

        EnsureTopUpdaterPillAttached();
        if (_topUpdaterPill == null) return;

        StopTopUpdaterScramble();
        _topUpdaterRestarting = false;
        bool wasHidden = _topUpdaterPill.Visibility != Visibility.Visible;
        _topUpdaterPill.Visibility = Visibility.Visible;

        if (!_topUpdaterBusy)
        {
            ApplyTopUpdaterAvailableVisual(manifest);
        }

        if (wasHidden)
            AnimateLiquidPillEntrance(_topUpdaterPill);

        ScheduleTopUpdaterPassthroughRefresh();
    }

    private void ReattachTopUpdaterPillIfNeeded()
    {
        if (_availableAppUpdateManifest == null) return;
        EnsureTopUpdaterPillAttached();
        if (_topUpdaterPill != null)
        {
            _topUpdaterPill.Visibility = Visibility.Visible;
            ScheduleTopUpdaterPassthroughRefresh();
        }
    }

    private void EnsureTopUpdaterPillAttached()
    {
        if (AppTitleBar == null || AppTitleBar.ColumnDefinitions.Count < 2)
            return;

        if (_topUpdaterPill != null && ReferenceEquals(_topUpdaterPill.Parent, AppTitleBar))
        {
            _topUpdaterPill.Height = UseGlassChrome ? TopUpdaterPillHeightGlass : TopUpdaterPillHeightCompact;
            return;
        }

        _topUpdaterMatrixBitmap ??= BuildTopUpdaterMatrixBitmap();

        var inkBrush = ThemeColor(TopUpdaterTextColor.A, TopUpdaterTextColor.R, TopUpdaterTextColor.G, TopUpdaterTextColor.B);
        var fontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");

        _topUpdaterStatusText = new TextBlock
        {
            Text = "Aktualizuji",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            FontFamily = fontFamily,
            Foreground = inkBrush,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        };

        var fillBrush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0.5),
            EndPoint = new Windows.Foundation.Point(1, 0.5)
        };
        fillBrush.GradientStops.Add(new GradientStop { Color = TopUpdaterFillStartColor, Offset = 0 });
        fillBrush.GradientStops.Add(new GradientStop { Color = TopUpdaterFillEndColor, Offset = 1 });

        _topUpdaterFill = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            Width = 0,
            Background = fillBrush,
            CornerRadius = new CornerRadius(3)
        };

        _topUpdaterTrack = new Border
        {
            Height = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Background = ThemeColor(TopUpdaterTrackColor.A, TopUpdaterTrackColor.R, TopUpdaterTrackColor.G, TopUpdaterTrackColor.B),
            BorderBrush = ThemeColor(TopUpdaterTrackBorderColor.A, TopUpdaterTrackBorderColor.R, TopUpdaterTrackBorderColor.G, TopUpdaterTrackBorderColor.B),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Child = _topUpdaterFill,
            Visibility = Visibility.Collapsed
        };
        _topUpdaterTrack.SizeChanged += (_, _) => UpdateTopUpdaterFillWidth();

        _topUpdaterRightText = new TextBlock
        {
            Text = "0%",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            FontFamily = fontFamily,
            Foreground = ThemeColor(TopUpdaterAccentTextColor.A, TopUpdaterAccentTextColor.R, TopUpdaterAccentTextColor.G, TopUpdaterAccentTextColor.B),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            TextAlignment = TextAlignment.Right,
            MinWidth = 34
        };

        var contentGrid = new Grid
        {
            Padding = new Thickness(12, 0, 12, 0),
            ColumnSpacing = 9,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(_topUpdaterStatusText, 0);
        Grid.SetColumn(_topUpdaterTrack, 1);
        Grid.SetColumn(_topUpdaterRightText, 2);
        contentGrid.Children.Add(_topUpdaterStatusText);
        contentGrid.Children.Add(_topUpdaterTrack);
        contentGrid.Children.Add(_topUpdaterRightText);

        var glassHighlightBrush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0.5, 0),
            EndPoint = new Windows.Foundation.Point(0.5, 1)
        };
        glassHighlightBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(26, 220, 255, 236), Offset = 0 });
        glassHighlightBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0, 220, 255, 236), Offset = 0.45 });

        var glassHighlight = new Border
        {
            Background = glassHighlightBrush,
            CornerRadius = new CornerRadius(14),
            Margin = new Thickness(1, 0, 1, 0),
            IsHitTestVisible = false
        };

        _topUpdaterHoverLayer = new Border
        {
            Background = ThemeColor(255, 111, 240, 162),
            Opacity = 0,
            CornerRadius = new CornerRadius(14),
            IsHitTestVisible = false
        };

        var layers = new Grid();
        layers.Children.Add(glassHighlight);
        layers.Children.Add(_topUpdaterHoverLayer);
        layers.Children.Add(contentGrid);

        var pill = new Border
        {
            Width = TopUpdaterPillWidth,
            Height = UseGlassChrome ? TopUpdaterPillHeightGlass : TopUpdaterPillHeightCompact,
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(1),
            BorderBrush = BuildLiquidFresnelRimBrush(
                Windows.UI.Color.FromArgb(204, 178, 255, 210),
                TopUpdaterBorderColor,
                Windows.UI.Color.FromArgb(72, 40, 148, 86)),
            Background = new ImageBrush
            {
                ImageSource = _topUpdaterMatrixBitmap,
                Stretch = Stretch.Fill
            },
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(UseGlassChrome ? 122 : 130, 0, 0, 0),
            Visibility = Visibility.Collapsed,
            Child = layers
        };

        AutomationProperties.SetAutomationId(pill, "top-updater-pill");
        AutomationProperties.SetName(pill, "Aktualizace Glass Optimizer");

        pill.PointerEntered += (_, _) =>
        {
            if (_topUpdaterHoverLayer != null && !_topUpdaterBusy)
                _topUpdaterHoverLayer.Opacity = 0.09;
        };
        pill.PointerExited += (_, _) =>
        {
            if (_topUpdaterHoverLayer != null)
                _topUpdaterHoverLayer.Opacity = 0;
        };
        pill.PointerPressed += (_, e) =>
        {
            if (_topUpdaterBusy) return;
            if (_topUpdaterHoverLayer != null)
                _topUpdaterHoverLayer.Opacity = 0.16;
            e.Handled = true;
        };
        pill.PointerReleased += (_, e) =>
        {
            if (_topUpdaterHoverLayer != null)
                _topUpdaterHoverLayer.Opacity = 0;
            if (_topUpdaterBusy || _availableAppUpdateManifest == null) return;
            e.Handled = true;
            SafeTaskService.Forget(StartTopUpdaterInstallAsync(_availableAppUpdateManifest), "update", "Top updater bar install");
        };
        pill.SizeChanged += (_, _) => ScheduleTopUpdaterPassthroughRefresh();

        Grid.SetColumn(pill, 0);
        Grid.SetColumnSpan(pill, 2);
        AppTitleBar.Children.Add(pill);
        _topUpdaterPill = pill;
    }

    private void ApplyTopUpdaterAvailableVisual(AppUpdateManifest manifest)
    {
        if (_topUpdaterPill == null || _topUpdaterStatusText == null || _topUpdaterTrack == null || _topUpdaterRightText == null)
            return;

        string publicVersion = RuntimeVersionInfo.PublicVersion(manifest.Version);
        _topUpdaterStatusText.Text = $"Aktualizace {publicVersion}";
        _topUpdaterTrack.Visibility = Visibility.Collapsed;
        _topUpdaterRightText.Visibility = Visibility.Visible;
        _topUpdaterRightText.Text = "Instalovat";
        _topUpdaterRightText.MinWidth = 0;

        string tip = $"Dostupná nová verze Glass Optimizer {publicVersion}.\nKliknutím spustíš stažení a tichou instalaci.";
        if (!string.IsNullOrWhiteSpace(manifest.Changelog))
        {
            string firstLine = manifest.Changelog.Trim().Split('\n')[0].Trim();
            if (firstLine.Length > 120) firstLine = firstLine[..120] + "…";
            tip += "\n" + firstLine;
        }
        ToolTipService.SetToolTip(_topUpdaterPill, tip);
    }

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
