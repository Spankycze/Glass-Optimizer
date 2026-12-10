using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private sealed class ExostenzaProgressState
    {
        internal bool PopupClosed { get; set; }
        internal int PreviousPercent { get; set; } = -1;
        internal string PreviousStatus { get; set; } = string.Empty;
    }

    private async Task RunExostenzaInstallFlowAsync(ExostenzaProgressState exoState, bool dryRun, CancellationTokenSource cts, Grid overlay, TextBlock detail, Action<int, string> setProgress)
    {
        if (dryRun)
        {
            setProgress(12, "Kontroluji nejnovější verzi…"); await Task.Delay(80, cts.Token);
            setProgress(25, "Hledám přímý download…"); await Task.Delay(80, cts.Token);
            setProgress(65, "Stahuji Exostenza…"); await Task.Delay(80, cts.Token);
            setProgress(82, "Rozbaluji balík…"); await Task.Delay(80, cts.Token);
            setProgress(92, "Vytvářím bod obnovení…"); await Task.Delay(80, cts.Token);
            setProgress(100, "Hotovo — instalační tok je připraven."); return;
        }
        string? pendingState = await GpuDriverService.ReconcilePendingExostenzaAsync(cts.Token);
        string? pendingVersion = GpuDriverService.TryGetPendingExostenzaVersion();
        if (!string.IsNullOrWhiteSpace(pendingVersion))
        {
            setProgress(100, $"Exostenza {pendingVersion} už byla spuštěna.");
            if (!exoState.PopupClosed)
                detail.Text = string.IsNullOrWhiteSpace(pendingState)
                    ? "GPU instalátor už běží nebo čekám na potvrzení instalace. Další download ani druhou instanci nespouštím."
                    : pendingState;
            return;
        }

        if (_gpuInfo == null) _gpuInfo = await GpuDriverService.DetectPrimaryGpuAsync();
        cts.Token.ThrowIfCancellationRequested();
        if (!GpuDriverService.IsExostenzaCompatible(_gpuInfo)) throw new InvalidOperationException("Exostenza je dostupná jen pro podporované NVIDIA RTX GPU.");
        _gpuExostenzaRelease = await GpuDriverService.CheckExostenzaAsync();
        cts.Token.ThrowIfCancellationRequested();
        if (_gpuExostenzaRelease == null) throw new InvalidOperationException("Aktuální Exostenza release se nepodařilo zjistit.");
        if (!exoState.PopupClosed) detail.Text = "Verze: " + _gpuExostenzaRelease.Version;
        // Keep only the package/partial for the release we are about to install.
        // This removes stale Exostenza downloads and extracted older releases automatically.
        GpuDriverService.CleanupExostenzaCache(_gpuExostenzaRelease.Version);
        setProgress(12, "Hledám přímý download…");
        _gpuExostenzaRelease = await GpuDriverService.ResolveExostenzaDownloadAsync(_gpuExostenzaRelease, cts.Token);
        if (string.IsNullOrWhiteSpace(_gpuExostenzaRelease.DownloadUrl)) throw new InvalidOperationException("Přímý Exostenza download nebyl nalezen.");
        string? cachedPackage = GpuDriverService.TryGetCachedPackage(_gpuExostenzaRelease);
        if (!string.IsNullOrWhiteSpace(cachedPackage))
        {
            setProgress(78, "Používám už stažený balík Exostenza " + _gpuExostenzaRelease.Version + "…");
            if (!exoState.PopupClosed) detail.Text = Path.GetFileName(cachedPackage);
        }
        else
        {
            setProgress(18, "Začínám stahování Exostenza " + _gpuExostenzaRelease.Version + "…");
        }
        var progress = new Progress<DriverDownloadProgress>(p =>
        {
            if (exoState.PopupClosed) return;
            int downloadPercent = p.Percent < 0 ? 18 : 18 + (int)Math.Round(p.Percent * 0.62);
            setProgress(downloadPercent, p.Percent >= 0 ? $"Stahuji Exostenza {_gpuExostenzaRelease.Version}… {p.Percent} %" : "Stahuji Exostenza…");
            if (!exoState.PopupClosed && p.Total.HasValue)
                detail.Text = $"{p.Received / 1048576d:0.0} / {p.Total.Value / 1048576d:0.0} MB";
        });
        _gpuDownloadedPackage = await GpuDriverService.DownloadAsync(_gpuExostenzaRelease, progress, cts.Token);
        setProgress(82, "Rozbaluji driver balík…");
        if (!exoState.PopupClosed) detail.Text = Path.GetFileName(_gpuDownloadedPackage);
        string installer = await GpuDriverService.ExtractArchiveAndFindSetupAsync(_gpuDownloadedPackage, cts.Token);
        setProgress(92, "Vytvářím bod obnovení…");
        if (!await WindowsActions.CreateRestorePointAsync("Before Exostenza GPU driver"))
            ReportMissingRollback("GPU driver", "Vrať se na předchozí driver ve Správcu zařízení.");
        cts.Token.ThrowIfCancellationRequested();
        setProgress(95, "Ověřuji instalační soubor…");
        var security = await FileSecurityService.InspectAsync(installer);
        cts.Token.ThrowIfCancellationRequested();
        LogService.Info("drivers", $"Exostenza setup sha256={security.Sha256} status={security.SignatureStatus} signer={security.Signer}");
        if (!security.IsTrustedSignature) throw new InvalidOperationException("Setup uvnitř Exostenza balíku nemá platný digitální podpis.");
        setProgress(98, "Spouštím NVIDIA instalátor…");
        if (!exoState.PopupClosed) detail.Text = Path.GetFileName(installer);
        cts.Token.ThrowIfCancellationRequested();
        GpuDriverService.LaunchInstaller(installer);
        setProgress(100, "Instalátor Exostenza byl spuštěn. Dočasné soubory budou odstraněny po dokončení instalace.");
        string installedVersion = _gpuExostenzaRelease.Version;
        // Persist cleanup intent so closing Optimizer does not cancel cleanup forever.
        // The next app start removes the archive/extracted payload safely.
        GpuDriverService.MarkExostenzaCleanupPending(installedVersion);
        SafeTaskService.Forget(
            GpuDriverService.MonitorPendingExostenzaAsync(installedVersion),
            "drivers",
            "Exostenza install read-back monitor");
        await Task.Delay(700, cts.Token);
        if (!exoState.PopupClosed) UnmountDialog(overlay);
    }
}

