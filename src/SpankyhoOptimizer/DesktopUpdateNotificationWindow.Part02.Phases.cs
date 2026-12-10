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

    private async Task<bool> OnPrimaryCompletionPhaseAsync()
    {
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
                if (_closed) return true;
                _status.Text = "Akce selhala.";
                _detail.Text = ex.Message;
                SetProgressFailureTone(true);
                _primary.IsEnabled = true;
                _secondary.IsEnabled = true;
            }
            finally { _busy = false; ConfigureWindow(); DisposeCancellationWhenIdle(); }
            return true;
        }
        return false;
    }

    private async Task OnPrimaryDownloadPhaseAsync()
    {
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

        await OnPrimaryDownloadPhaseAsyncPhase(generation, token, progress);
    }
}
