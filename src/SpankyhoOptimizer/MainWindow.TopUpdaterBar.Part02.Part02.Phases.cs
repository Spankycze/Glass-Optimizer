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

    private async Task StartTopUpdaterInstallAsyncPhase(AppUpdateManifest manifest, System.Threading.Mutex updateMutex, CancellationToken token)
    {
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
}
