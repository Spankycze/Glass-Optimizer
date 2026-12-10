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

    private async Task OnPrimaryDownloadPhaseAsyncPhase(long generation, CancellationToken token, Progress<DesktopUpdateProgress> progress)
    {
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
}
