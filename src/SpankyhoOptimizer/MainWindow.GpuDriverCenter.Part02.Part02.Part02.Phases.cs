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

    private async Task CheckGpuDriverUpdatesAsyncPhase()
    {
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
}
