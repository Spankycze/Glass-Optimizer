using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void BuildFixerStaticActionBatchPhase(StackPanel host, int batch)
    {
        switch (batch)
        {
            case 0:
                host.Children.Add(ActionCard("Microsoft Store", "Vyčistí Store cache přes oficiální WSReset bez odinstalace aplikací.", "Reset Store", ResetStoreCacheAsync));
                break;
            case 1:
                host.Children.Add(ActionCard("Network repair", "Vyčistí DNS cache a resetuje Winsock. Použij při problémech se sítí.", "Opravit síť", RepairNetworkAsync));
                break;
            case 2:
                host.Children.Add(ActionCard("GPU / NVIDIA repair", "Přejde do GPU centra se správou grafického ovladače.", "Otevřít GPU", OpenGpuRepairCenterAsync));
                break;
            case 3:
                host.Children.Add(ActionCard("Game Bar / Capture", "Otevře systémové nastavení Game Baru a záznamu bez slepého přepisování policy.", "Otevřít", OpenGameBarSettingsAsync));
                break;
            case 4:
                host.Children.Add(ActionCard("System File Checker", "Spustí SFC /scannow skrytě. Použij při podezření na poškozené systémové soubory.", "Spustit SFC", async () =>
                {
                    await WindowsActions.RunSfcAsync();
                    InvalidateFixerDynamicCache();
                    await ShowMessageAsync("SFC", "Kontrola systémových souborů byla dokončena.");
                }));
                break;
            case 5:
                host.Children.Add(ActionCard("DISM RestoreHealth", "Opraví Windows component store. Použij při poškození komponent.", "Spustit DISM", async () =>
                {
                    await WindowsActions.RunDismRepairAsync();
                    InvalidateFixerDynamicCache();
                    await ShowMessageAsync("DISM", "RestoreHealth dokončen.");
                }));
                break;
            case 6:
                host.Children.Add(ActionCard("Restart Exploreru", "Rychlá oprava Explorer/UI bez restartu PC.", "Restart Explorer", async () =>
                {
                    await WindowsActions.RestartExplorerAsync();
                    InvalidateFixerDynamicCache();
                }));
                break;
        }
    }
}

