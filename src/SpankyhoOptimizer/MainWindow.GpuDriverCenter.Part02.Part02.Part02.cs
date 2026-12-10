using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Storage.Pickers;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private async Task CheckGpuDriverUpdatesAsync()
    {
        if (_gpuInfo == null) _gpuInfo = await GpuDriverService.DetectPrimaryGpuAsync();
        if (_gpuInfo == null)
        {
            if (_gpuDriverStatus != null) _gpuDriverStatus.Text = "GPU se nepodařilo detekovat.";
            SetGpuDriverUpdateBadge("DETEKCE SELHALA", updateAvailable: false);
            ShowActionFeedback("GPU Driver Center", ActionFeedbackKind.Failed, "GPU se nepodařilo detekovat. Použij Zkontrolovat ovladače pro nový pokus.");
            return;
        }
        try
        {
            _gpuOfficialRelease = await GpuDriverService.CheckOfficialAsync(_gpuInfo);
            bool updateAvailable = _gpuOfficialRelease != null && GpuDriverService.IsNewer(_gpuOfficialRelease.Version, _gpuInfo.DisplayVersion);
            if (_gpuOfficialText != null)
            {
                _gpuOfficialText.Text = _gpuOfficialRelease == null ? "Automatická kontrola pro tento model není dostupná — použij oficiální stránku nebo vlastní EXE." :
                    $"Nainstalováno: {_gpuInfo.DisplayVersion}  •  Nejnovější: {_gpuOfficialRelease.Version}  •  Zdroj: NVIDIA  •  {(updateAvailable ? "AKTUALIZACE DOSTUPNÁ" : "AKTUÁLNÍ")}";
            }
            SetGpuDriverUpdateBadge(_gpuOfficialRelease == null ? "RUČNÍ KONTROLA" : updateAvailable ? "AKTUALIZACE DOSTUPNÁ" : "AKTUÁLNÍ", updateAvailable);
            if (GpuDriverService.IsExostenzaCompatible(_gpuInfo))
            {
                _gpuExostenzaRelease = await GpuDriverService.CheckExostenzaAsync();
                if (_gpuCommunityText != null) _gpuCommunityText.Text = $"Nainstalováno: {_gpuInfo.DisplayVersion}  •  Nejnovější: {_gpuExostenzaRelease?.Version ?? "?"}  •  Zdroj: Exostenza / Guru3D";
            }
            ShowActionFeedback(
                "GPU Driver Center",
                ActionFeedbackKind.Verified,
                _gpuOfficialRelease == null
                    ? "GPU byl ověřen, ale automatická kontrola verze pro tento model není dostupná."
                    : updateAvailable
                        ? $"Dostupná aktualizace {_gpuOfficialRelease.Version}."
                        : $"Ovladač {_gpuInfo.DisplayVersion} je aktuální.");
        }
        catch (Exception ex)
        {
            LogService.Error("GPU driver update check failed", ex);
            SetGpuDriverUpdateBadge("KONTROLA SELHALA", updateAvailable: false);
            ShowActionFeedback("GPU Driver Center", ActionFeedbackKind.Failed, ex.Message);
            await ShowStyledInfoAsync("GPU Driver Center", "Kontrola aktualizací selhala: " + ex.Message);
        }
    }

    private async Task DownloadOfficialGpuDriverAsync()
    {
        if (_gpuInfo == null || _gpuOfficialRelease == null) await CheckGpuDriverUpdatesAsync();
        if (_gpuOfficialRelease == null) { await ShowStyledInfoAsync("Oficiální ovladač", "Automatické stažení pro tento GPU model zatím není dostupné. Použij oficiální stránku nebo vyber vlastní ovladač."); return; }
        try
        {
            SetGpuDriverStatus("Připravuji stažení oficiálního ovladače…");
            var progress = new Progress<DriverDownloadProgress>(p => SetGpuDriverStatus(p.Percent >= 0 ? $"Stahuji NVIDIA {_gpuOfficialRelease.Version}… {p.Percent} %" : $"Stahuji NVIDIA {_gpuOfficialRelease.Version}…"));
            _gpuDownloadedPackage = await GpuDriverService.DownloadAsync(_gpuOfficialRelease, progress);
            if (string.IsNullOrWhiteSpace(_gpuDownloadedPackage) || !File.Exists(_gpuDownloadedPackage) || new FileInfo(_gpuDownloadedPackage).Length <= 0)
                throw new InvalidOperationException("Stažený GPU instalační balík nebyl po downloadu nalezen nebo je prázdný.");
            SetGpuDriverStatus("Staženo: " + Path.GetFileName(_gpuDownloadedPackage));
            ShowActionFeedback("GPU driver", ActionFeedbackKind.Info, "Oficiální instalační balík byl stažen, fyzicky ověřen v cache a čeká na instalaci.");
        }
        catch (Exception ex)
        {
            LogService.Error("Official GPU driver download failed", ex);
            SetGpuDriverStatus("Stažení selhalo.");
            ShowActionFeedback("GPU driver", ActionFeedbackKind.Failed, ex.Message);
            await ShowStyledInfoAsync("GPU Driver Center", ex.Message);
        }
    }

    private async Task InstallExostenzaOneClickAsync()
    {
        if (!GpuDriverService.IsExostenzaCompatible(_gpuInfo))
        {
            await ShowStyledInfoAsync("Exostenza Edition", "Exostenza je povolená jen pro podporované NVIDIA RTX GPU.");
            return;
        }
        await RunExostenzaInstallPopupAsync();
    }

    private async Task InstallDownloadedGpuDriverAsync()
    {
        if (string.IsNullOrWhiteSpace(_gpuDownloadedPackage) || !File.Exists(_gpuDownloadedPackage)) { await ShowStyledInfoAsync("GPU Driver Center", "Nejdřív driver stáhni nebo vyber vlastní instalační balík."); return; }
        bool community = _gpuDownloadedPackage.Contains("Exostenza", StringComparison.OrdinalIgnoreCase) || _gpuExostenzaRelease?.DownloadUrl?.Length > 0 && Path.GetExtension(_gpuDownloadedPackage).Equals(".rar", StringComparison.OrdinalIgnoreCase);
        string warning = community ? "Jde o Community / Unsupported driver. Před spuštěním vytvořím bod obnovení. Pokračovat?" : "Spustit stažený oficiální driver instalátor?";
        if (!await ShowStyledConfirmAsync("Instalace GPU driveru", warning, "Spustit instalaci", "Zrušit", community ? "Exostenza Edition" : "Official Driver")) return;
        try
        {
            if (community && !await WindowsActions.CreateRestorePointAsync("Before community GPU driver"))
                ReportMissingRollback("GPU driver", "Vrať se na předchozí driver ve Správcu zařízení.");
            string package = _gpuDownloadedPackage;
            string ext = Path.GetExtension(package).ToLowerInvariant();
            string installer = ext == ".exe" ? package : await GpuDriverService.ExtractArchiveAndFindSetupAsync(package);
            SetGpuDriverStatus("Ověřuji podpis instalačního souboru…");
            var security = await FileSecurityService.InspectAsync(installer);
            LogService.Info("drivers", $"Installer security sha256={security.Sha256} status={security.SignatureStatus} signer={security.Signer}");
            if (!community && Path.GetFileName(package).StartsWith("NVIDIA_Official_", StringComparison.OrdinalIgnoreCase))
                FileSecurityService.RequireMicrosoftOrNvidia(security);
            SetGpuDriverStatus("Spouštím instalátor: " + Path.GetFileName(installer));
            GpuDriverService.LaunchInstaller(installer);
            ShowActionFeedback("GPU driver", ActionFeedbackKind.Info, "Instalátor byl spuštěn. Výsledek instalace se ověří až po dokončení instalátoru / restartu.");
        }
        catch (Exception ex)
        {
            LogService.Error("GPU driver install launch failed", ex);
            ShowActionFeedback("GPU driver", ActionFeedbackKind.Failed, ex.Message);
            await ShowStyledInfoAsync("GPU Driver Center", "Instalátor se nepodařilo spustit: " + ex.Message);
        }
    }

    private async Task PickAndInstallDriverAsync()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".exe"); picker.FileTypeFilter.Add(".zip"); picker.FileTypeFilter.Add(".rar"); picker.FileTypeFilter.Add(".7z");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var file = await picker.PickSingleFileAsync(); if (file == null) return;
        _gpuDownloadedPackage = file.Path; SetGpuDriverStatus("Vybráno: " + file.Name);
        await InstallDownloadedGpuDriverAsync();
    }

    private void SetGpuDriverStatus(string text)
    {
        int generation = _navigationGeneration;
        var status = _gpuDriverStatus;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (generation == _navigationGeneration && _section == "gpu" && status != null && ReferenceEquals(_gpuDriverStatus, status) && status.Parent != null)
                status.Text = text;
        });
    }

    private void SetGpuDriverUpdateBadge(string text, bool updateAvailable)
    {
        int generation = _navigationGeneration;
        var badge = _gpuUpdateBadge;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (generation != _navigationGeneration || _section != "gpu" || badge == null || !ReferenceEquals(_gpuUpdateBadge, badge) || badge.Parent == null) return;
            badge.Text = text;
            badge.Foreground = updateAvailable ? WarningBrush() : text == "AKTUÁLNÍ" ? SuccessBrush() : InfoBrush();
        });
    }
}
