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

    private async Task<DesktopUpdateCompletion> ExostenzaDownloadPhaseAsync(DriverReleaseInfo release, IProgress<DesktopUpdateProgress> uiProgress, CancellationToken token)
    {
                DriverReleaseInfo resolved = release;
                GpuDriverService.CleanupExostenzaCache(release.Version);
                uiProgress.Report(new DesktopUpdateProgress(6, "Hledám přímý Exostenza download…"));

                resolved = await GpuDriverService.ResolveExostenzaDownloadAsync(resolved, token);
                if (string.IsNullOrWhiteSpace(resolved.DownloadUrl))
                    throw new InvalidOperationException("Přímý Exostenza download nebyl nalezen.");

                string? package = GpuDriverService.TryGetCachedPackage(resolved);
                if (string.IsNullOrWhiteSpace(package))
                {
                    var progress = new Progress<DriverDownloadProgress>(p =>
                    {
                        int sourcePercent = p.Percent < 0 ? 0 : Math.Clamp(p.Percent, 0, 100);
                        int percent = 10 + (int)Math.Round(sourcePercent * 0.65);
                        string detail = p.Total.HasValue
                            ? $"{p.Received / 1048576d:0.0} / {p.Total.Value / 1048576d:0.0} MB"
                            : $"{p.Received / 1048576d:0.0} MB";
                        uiProgress.Report(new DesktopUpdateProgress(
                            percent,
                            $"Stahuji Exostenza {release.Version}…",
                            detail));
                    });
                    package = await GpuDriverService.DownloadAsync(resolved, progress, token);
                }
                else
                {
                    uiProgress.Report(new DesktopUpdateProgress(75, "Používám už stažený Exostenza balík.", Path.GetFileName(package)));
                }

                uiProgress.Report(new DesktopUpdateProgress(82, "Rozbaluji driver balík…", Path.GetFileName(package)));
                string installer = await GpuDriverService.ExtractArchiveAndFindSetupAsync(package, token);

                uiProgress.Report(new DesktopUpdateProgress(91, "Ověřuji NVIDIA setup…", Path.GetFileName(installer)));
                var security = await FileSecurityService.InspectAsync(installer, token);
                token.ThrowIfCancellationRequested();
                if (!security.IsTrustedSignature)
                    throw new InvalidOperationException("Setup uvnitř Exostenza balíku nemá platný digitální podpis.");

                uiProgress.Report(new DesktopUpdateProgress(96, "Připravuji bezpečnou instalaci…", security.Signer));
                if (!await WindowsActions.CreateRestorePointAsync("Before Exostenza GPU driver"))
                    ReportMissingRollback("GPU driver", "Vrať se na předchozí driver ve Správcu zařízení.");
                token.ThrowIfCancellationRequested();

                uiProgress.Report(new DesktopUpdateProgress(100, "Exostenza je připravená.", $"Verze {release.Version}"));

                return new DesktopUpdateCompletion(
                    "Driver je stažený, rozbalený a ověřený.",
                    "Nainstalovat",
                     null,
                     "Před instalací byl vytvořen bod obnovení.",
                     async (installProgress, installToken) =>
                     {
                         installToken.ThrowIfCancellationRequested();
                         installProgress.Report(new DesktopUpdateProgress(97, "Spouštím instalaci driveru…", release.Version));
                         GpuDriverService.LaunchInstaller(installer);
                         GpuDriverService.MarkExostenzaCleanupPending(release.Version);
                         for (int attempt = 0; attempt < 36; attempt++)
                         {
                             installToken.ThrowIfCancellationRequested();
                              if (GpuDriverService.IsKnownGpuInstallerRunning())
                              {
                                  installProgress.Report(new DesktopUpdateProgress(
                                      97, "Instaluji Exostenza driver…", release.Version));
                             }
                             else
                             {
                                 string? state = await GpuDriverService.ReconcilePendingExostenzaAsync(installToken);
                                 if (state?.Contains("nainstalována a ověřena", StringComparison.OrdinalIgnoreCase) == true)
                                 {
                                     installProgress.Report(new DesktopUpdateProgress(100, "Driver je nainstalovaný a ověřený.", release.Version));
                                     return;
                                 }
                                 installProgress.Report(new DesktopUpdateProgress(99, "Ověřuji výsledek instalace driveru…", state ?? release.Version));
                             }
                             await Task.Delay(TimeSpan.FromSeconds(5), installToken);
                         }
                         throw new TimeoutException("Instalaci driveru se nepodařilo včas ověřit.");
                     });
    }
}

