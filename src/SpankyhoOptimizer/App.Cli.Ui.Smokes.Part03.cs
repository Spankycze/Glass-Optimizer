using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> RunFullSmokeAsync(string[] cli, long windowActivatedMs, MainWindow fullMw)
    {
            try
            {
                var navigationFailuresAtStart = await RunFullSmokePhaseAAsync(cli, windowActivatedMs, fullMw);
                var fullPhase = await RunFullSmokePhaseBAsync(cli, fullMw);
                await RunFullSmokePhaseCAsync(cli, fullMw, navigationFailuresAtStart, fullPhase);
            }
            catch (Exception ex) { LogService.Error("FULL_SMOKE_FAIL", ex); Environment.Exit(51); }
            return true;
    }

    private async Task<bool> RunStartupSmokeAsync(string[] cli, long windowActivatedMs)
    {
            await Task.Delay(2500);
            LogService.Info($"STARTUP_SMOKE_OK activatedMs={windowActivatedMs}");
            Environment.Exit(0);
            return true;
    }

    private async Task<bool> RunPowerPreviewAsync(string[] cli, long windowActivatedMs, MainWindow powerPreviewMw)
    {
            await Task.Delay(350);
            await powerPreviewMw.ShowPowerPreviewAsync();
            return true;
    }

    private async Task<bool> RunPowerUiSmokeAsync2(string[] cli, long windowActivatedMs, MainWindow powerMw)
    {
            await Task.Delay(250);
            await powerMw.RunPowerUiSmokeAsync();
            Environment.Exit(0);
            return true;
    }

    private async Task<bool> RunNicUiSmokeAsync(string[] cli, long windowActivatedMs, MainWindow nicMw)
    {
            await Task.Delay(500);
            await nicMw.RunNicUiSmokeAsync();
            Environment.Exit(0);
            return true;
    }

    private async Task<bool> RunMtuSmokeAsync(string[] cli, long windowActivatedMs, MainWindow mtuMw)
    {
            await Task.Delay(250);
            await mtuMw.RunMtuReadbackSmokeAsync();
            Environment.Exit(0);
            return true;
    }

    private async Task<bool> RunMtuProbeSmokeAsync(string[] cli, long windowActivatedMs, MainWindow mtuProbeMw)
    {
            await Task.Delay(250);
            await mtuProbeMw.RunMtuProbeSmokeAsync();
            Environment.Exit(0);
            return true;
    }
}

