using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private readonly List<DesktopUpdateNotificationWindow> _desktopUpdateNotifications = new();

    private async Task CheckDesktopUpdateNotificationsAsync()
    {
        if (Environment.GetCommandLineArgs().Any(x =>
                x.Contains("smoke", StringComparison.OrdinalIgnoreCase) ||
                x.Contains("benchmark", StringComparison.OrdinalIgnoreCase)))
            return;

        CancellationToken windowToken = _windowLifetimeCts.Token;
        try
        {
            await Task.Delay(2200, windowToken);

            int stackIndex = 0;
            AppUpdateCheck appUpdate = await AppUpdateService.CheckAsync(windowToken);
            windowToken.ThrowIfCancellationRequested();
            if (appUpdate.Available && appUpdate.Manifest != null)
            {
                ShowTopUpdaterPill(appUpdate.Manifest);
            }

            await Task.Delay(350, windowToken);

            GpuDriverInfo? gpu = await GpuDriverService.DetectPrimaryGpuAsync(windowToken);
            if (!GpuDriverService.IsExostenzaCompatible(gpu))
                return;

            DriverReleaseInfo? exostenza = await GpuDriverService.CheckExostenzaAsync(windowToken);
            windowToken.ThrowIfCancellationRequested();
            if (exostenza == null ||
                string.IsNullOrWhiteSpace(exostenza.Version) ||
                exostenza.Version == "?" ||
                gpu == null ||
                !GpuDriverService.IsNewer(exostenza.Version, gpu.DisplayVersion))
                return;

            ShowExostenzaDesktopNotification(gpu, exostenza, stackIndex);
        }
        catch (OperationCanceledException) when (windowToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            LogService.Error("update", "Desktop update notification check failed", ex);
        }
    }

    private void ShowAppUpdateDesktopNotification(AppUpdateManifest manifest, int stackIndex)
        => SafeTaskService.Forget(RunAutomaticAppUpdatePopupAsync(manifest, stackIndex), "update", "Automatic application update");

    internal static async Task<bool> RunAutomaticAppUpdatePopupAsync(
        AppUpdateManifest manifest, int stackIndex = 0, int updateSourcePid = 0)
    {
        using var updateMutex = new Mutex(false, @"Local\GlassOptimizerAutomaticUpdatePopup");
        bool ownsMutex;
        try { ownsMutex = updateMutex.WaitOne(TimeSpan.Zero); }
        catch (AbandonedMutexException) { ownsMutex = true; }
        if (!ownsMutex) return false;
        try
        {
        var window = new DesktopUpdateNotificationWindow(
            "Spanky Update",
            "Je k dispozici nová aktualizace",
            "Nová verze " + manifest.Version,
            string.IsNullOrWhiteSpace(manifest.Changelog)
                ? "Je dostupná nová verze Optimizeru. Installer se před spuštěním kryptograficky ověří."
                : manifest.Changelog!,
            async (uiProgress, token) =>
            {
                var progress = new Progress<AppUpdateDownloadProgress>(p =>
                {
                    int percent = p.Percent < 0 ? 3 : Math.Clamp(p.Percent, 0, 100) * 48 / 100;
                    string detail = p.Total.HasValue
                        ? $"{p.Received / 1048576d:0.0} / {p.Total.Value / 1048576d:0.0} MB"
                        : $"{p.Received / 1048576d:0.0} MB";
                    uiProgress.Report(new DesktopUpdateProgress(
                        percent,
                        $"Stahuji Glass Optimizer {RuntimeVersionInfo.PublicVersion(manifest.Version)}…",
                        detail));
                });

                string path = await AppUpdateService.DownloadAsync(manifest, progress, token);
                uiProgress.Report(new DesktopUpdateProgress(50, "Installer je stažený a ověřený.", Path.GetFileName(path)));

                return new DesktopUpdateCompletion(
                    "Aktualizace je připravená k instalaci.",
                    "Nainstalovat",
                     null,
                     "SHA-256 + podpis manifestu ověřen.",
                      async (installProgress, installToken) =>
                      {
                           installToken.ThrowIfCancellationRequested();
                           installProgress.Report(new DesktopUpdateProgress(50, "Spouštím tichou instalaci…"));
                           using var installer = AppUpdateService.LaunchInstallerForUpdate(path, manifest.Sha256, silent: true, updateSourcePid);
                           using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(30));
                           try
                           {
                               using var wait = CancellationTokenSource.CreateLinkedTokenSource(installToken, timeout.Token);
                               await installer.WaitForExitAsync(wait.Token);
                            }
                            catch (OperationCanceledException) when (installToken.IsCancellationRequested)
                            {
                               try { await installer.WaitForExitAsync(timeout.Token); }
                               catch (OperationCanceledException) when (timeout.IsCancellationRequested)
                               {
                                   try { installer.Kill(entireProcessTree: true); } catch { }
                                   throw new TimeoutException("Po zrušení popupu instalátor nedokončil práci do 30 minut.");
                               }
                               throw;
                            }
                           catch (OperationCanceledException) when (timeout.IsCancellationRequested)
                           {
                               try { installer.Kill(entireProcessTree: true); } catch { }
                               throw new TimeoutException("Instalátor nedokončil práci do 30 minut.");
                           }
                           if (!AppUpdateService.IsSuccessfulInstallerExitCode(installer.ExitCode))
                               throw new InvalidOperationException($"Instalace aktualizace selhala ({installer.ExitCode}).");
                      });
            },
            stackIndex);

        var closed = new TaskCompletionSource<bool>();
        window.Closed += (_, _) => closed.TrySetResult(window.CompletedSuccessfully);
        await window.StartAutomaticUpdateAsync();
        return await closed.Task;
        }
        finally { updateMutex.ReleaseMutex(); }
    }


}
