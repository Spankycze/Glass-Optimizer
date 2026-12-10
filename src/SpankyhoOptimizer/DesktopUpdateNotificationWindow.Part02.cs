using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

internal sealed partial class DesktopUpdateNotificationWindow
{
    private static Button BuildButton(string text, bool primary) => new()
    {
        Content = text,
        Height = 38,
        CornerRadius = new CornerRadius(8),
        BorderThickness = new Thickness(1),
        BorderBrush = new SolidColorBrush(primary
            ? Windows.UI.Color.FromArgb(255, 120, 120, 120)
            : Windows.UI.Color.FromArgb(255, 80, 80, 80)),
        Background = new SolidColorBrush(primary
            ? Windows.UI.Color.FromArgb(255, 64, 64, 64)
            : Windows.UI.Color.FromArgb(255, 40, 40, 40)),
        Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 242, 249, 252)),
        FontWeight = FontWeights.SemiBold
    };

    // Green while working; red after an actual failure. Reset before retries
    // so stale error colors do not leak into a new download.
    private void SetProgressFailureTone(bool failed)
    {
        _status.Visibility = Visibility.Visible;
        _percent.Visibility = Visibility.Visible;
        _detail.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
        var color = failed
            ? Windows.UI.Color.FromArgb(255, 251, 130, 133)
            : Windows.UI.Color.FromArgb(255, 83, 252, 24);
        _status.Foreground = new SolidColorBrush(failed ? color : Windows.UI.Color.FromArgb(255, 226, 238, 229));
        _percent.Foreground = new SolidColorBrush(color);
        _fill.Background = new SolidColorBrush(failed
            ? Windows.UI.Color.FromArgb(255, 210, 78, 92)
            : Windows.UI.Color.FromArgb(255, 83, 252, 24));
    }

    private void SetFillPercent(int percent)
    {
        _track.UpdateLayout();
        double width = Math.Max(0, _track.ActualWidth - _track.BorderThickness.Left - _track.BorderThickness.Right);
        SetFillWidth(width * Math.Clamp(percent, 0, 100) / 100d);
    }

    private void SetFillWidth(double width)
    {
        double currentWidth = _fill.ActualWidth;
        _fillAnimation?.Stop();
        _fill.Width = currentWidth;
        if (_closed || (App.IsSmokeUi && !_visualPreview) || !UiMotionSettingsService.EffectiveEnabled ||
            !Timeline.AllowDependentAnimations || !_track.IsLoaded || Math.Abs(width - currentWidth) < .5)
        {
            _fill.Width = width;
            return;
        }

        var animation = new DoubleAnimation
        {
            EnableDependentAnimation = true,
            From = currentWidth,
            To = width,
            Duration = TimeSpan.FromMilliseconds(180),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(animation, _fill);
        Storyboard.SetTargetProperty(animation, "Width");
        _fillAnimation = new Storyboard();
        _fillAnimation.Children.Add(animation);
        _fillAnimation.Begin();
    }

    private void DisposeCancellationWhenIdle()
    {
        if (!_closed || _busy || _ctsDisposed) return;
        _ctsDisposed = true;
        _cts.Dispose();
    }

    private async Task OnPrimaryAsync()
    {
        if (_closed || _busy) return;
        if (_completionAction != null || _completionProgressAction != null)
        {
            try
            {
                _busy = true;
                _primary.IsEnabled = false;
                _secondary.IsEnabled = false;
                if (_completionProgressAction != null)
                {
                    IProgress<DesktopUpdateProgress> completionProgress = new InlineProgress<DesktopUpdateProgress>(p =>
                    {
                        if (!_closed && _busy && !_cts.IsCancellationRequested)
                        {
                            int percent = Math.Clamp(p.Percent, 0, 100);
                            SetFillPercent(percent);
                            _percent.Text = percent + " %";
                            _status.Text = p.Status;
                            if (p.Detail != null) _detail.Text = p.Detail;
                            ConfigureWindow();
                        }
                    });
                    await _completionProgressAction(completionProgress, _cts.Token);
                }
                else
                    await _completionAction();
                CompletedSuccessfully = true;
                if (!_closed) Close();
            }
            catch (Exception ex)
            {
                if (_closed) return;
                _status.Text = "Akce selhala.";
                _detail.Text = ex.Message;
                SetProgressFailureTone(true);
                _primary.IsEnabled = true;
                _secondary.IsEnabled = true;
            }
            finally { _busy = false; ConfigureWindow(); DisposeCancellationWhenIdle(); }
            return;
        }

        _busy = true;
        SetProgressFailureTone(false);
        long generation = ++_downloadGeneration;
        CancellationToken token = _cts.Token;
        _primary.IsEnabled = false;
        _secondary.Content = "Zru\u0161it";
        SetFillWidth(0);
        _track.Visibility = Visibility.Visible;
        _status.Text = "P\u0159ipravuji stahov\u00e1n\u00ed\u2026";
        _detail.Text = "";
        _percent.Text = "0 %";
        ConfigureWindow();

        var progress = new Progress<DesktopUpdateProgress>(p =>
        {
            if (_closed || !_busy || token.IsCancellationRequested || generation != _downloadGeneration) return;
            int percent = Math.Clamp(p.Percent, 0, 100);
            SetFillPercent(percent);
            _percent.Text = percent + " %";
            _status.Text = p.Status;
            if (p.Detail != null) _detail.Text = p.Detail;
            ConfigureWindow();
        });

        try
        {
            DesktopUpdateCompletion result = await _downloadAction(progress, token);
            if (_closed) return;
            token.ThrowIfCancellationRequested();
            _status.Text = result.Status;
            if (!string.IsNullOrWhiteSpace(result.Detail)) _detail.Text = result.Detail;
            bool hasPostDownloadProgress = result.PrimaryProgressAction != null;
            SetFillPercent(hasPostDownloadProgress ? 50 : 100);
            _percent.Text = hasPostDownloadProgress ? "50 %" : "100 %";
            _primary.Content = result.PrimaryText;
            _completionAction = result.PrimaryAction;
            _completionProgressAction = result.PrimaryProgressAction;
            _primary.IsEnabled = result.PrimaryAction != null;
            if (_completionProgressAction != null)
                _primary.IsEnabled = true;
            _secondary.Content = "Zav\u0159\u00edt";
            if (_automaticUpdate && (_completionProgressAction != null || _completionAction != null))
            {
                // Reject queued download reports before the installer becomes the active operation.
                _downloadGeneration++;
                _busy = false;
                await OnPrimaryAsync();
            }
        }
        catch (OperationCanceledException)
        {
            if (_closed) return;
            _status.Text = "Stahov\u00e1n\u00ed zru\u0161eno.";
            _detail.Text = "";
            _percent.Text = "";
            _track.Visibility = Visibility.Collapsed;
            _primary.Content = "St\u00e1hnout";
            _primary.IsEnabled = true;
            _secondary.Content = "Pozd\u011bji";
        }
        catch (Exception ex)
        {
            if (_closed) return;
            _status.Text = "Aktualizaci se nepoda\u0159ilo st\u00e1hnout.";
            _detail.Text = ex.Message;
            SetProgressFailureTone(true);
            _percent.Text = "CHYBA";
            _primary.Content = "Zkusit znovu";
            _primary.IsEnabled = true;
            _secondary.Content = "Zav\u0159\u00edt";
        }
        finally
        {
            // Invalidate queued callbacks before a retry or completion action can become busy.
            if (generation == _downloadGeneration) _downloadGeneration++;
            _busy = false;
            ConfigureWindow();
            DisposeCancellationWhenIdle();
        }
    }

    public async Task StartAutomaticUpdateAsync()
    {
        _automaticUpdate = true;
        ShowWithoutActivation();
        await OnPrimaryAsync();
    }

    public void ShowWithoutActivation()
    {
        try
        {
            ConfigureWindow();
            var hwnd = WindowNative.GetWindowHandle(this);
            WindowId id = Win32Interop.GetWindowIdFromWindow(hwnd);
            AppWindow appWindow = AppWindow.GetFromWindowId(id);
            appWindow.Show(false);
            RunEntranceAnimation();
        }
        catch (Exception initialEx)
        {
            // Native no-activate fallback: updater notifications must never steal focus.
            try
            {
                var hwnd = WindowNative.GetWindowHandle(this);
                ShowWindow(hwnd, SwShowNoActivate);
            }
            catch (Exception fallbackEx)
            {
                LogService.Error("update", "No-activate popup fallback failed: " + initialEx.Message, fallbackEx);
            }
        }
    }

    private void RunEntranceAnimation()
    {
        if ((App.IsSmokeUi && !_visualPreview) || !UiMotionSettingsService.EffectiveEnabled || Content is not UIElement element) return;
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            visual.Opacity = 1f; // A failed animation must never leave the content invisible.
            var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, 0f);
            fade.InsertKeyFrame(0.45f, 0.72f);
            fade.InsertKeyFrame(1f, 1f);
            fade.Duration = TimeSpan.FromMilliseconds(180);
            visual.StartAnimation("Opacity", fade);
        }
        catch { }
    }

    private void ConfigureWindow()
    {
        if (_closed) return;
        _ = DesktopPopupWindowFrame.TryConfigure(
            this, WindowWidth, _stackIndex, _visualPreview,
            "POPUP", "update",
            "Desktop update popup positioning failed; later activation may retry", _chrome);
    }
}
