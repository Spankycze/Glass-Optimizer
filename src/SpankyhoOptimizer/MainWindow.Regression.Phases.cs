using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    public async Task RunRegressionSmokeTestAsyncPhase(int repeatedNavigationPasses, System.Threading.CancellationToken token)
    {
        var services = await new ServiceCatalogService().GetAsync();
        if (services.Count == 0) throw new InvalidOperationException("Regression: seznam služeb je prázdný.");
        LogService.Info("regression", $"Services={services.Count}");

        var tasks = await new TaskSchedulerService().GetBasicAsync();
        if (tasks.Count == 0) throw new InvalidOperationException("Regression: Task Scheduler inventář je prázdný.");
        LogService.Info("regression", $"Tasks={tasks.Count}");

        var gpu = await GpuDriverService.DetectPrimaryGpuAsync(token);
        if (gpu == null) throw new InvalidOperationException("Regression: GPU nebyla detekována.");
        LogService.Info("regression", $"GPU={gpu.Name} driver={gpu.DisplayVersion}");

        LogService.Info("regression", "CHECKPOINT power-before");
        var power = await ProcessRunner.RunAsync("powercfg.exe", "/getactivescheme", TimeSpan.FromSeconds(10), token);
        LogService.Info("regression", "CHECKPOINT power-after");
        if (!power.Success || string.IsNullOrWhiteSpace(power.StdOut))
            throw new InvalidOperationException("Regression: active power plan nelze načíst.");

        await PowerPlanStateService.ReadAsync(token);
        InvalidatePowerPageCache();
        await ShowSectionAsync("power");
        int powerGeneration = _navigationGeneration;
        object? powerRoot = ContentStack.Children.Count > 0 ? ContentStack.Children[0] : null;
        for (int i = 0; i < 100; i++)
            await ShowSectionAsync("power");
        if (_navigationGeneration != powerGeneration || ContentStack.Children.Count == 0 ||
            !ReferenceEquals(ContentStack.Children[0], powerRoot))
            throw new InvalidOperationException("Regression: fresh Power page did not use same-section fast-path.");
        LogService.Info("perf", "POWER_SAME_SECTION_FASTPATH_SMOKE_OK calls=100");

        LogService.Info("regression", "CHECKPOINT nic-before");
        string nic = await PerformanceProfilesService.GetNicPerformanceSummaryAsync(token);
        LogService.Info("regression", "CHECKPOINT nic-after");
        if (string.IsNullOrWhiteSpace(nic)) throw new InvalidOperationException("Regression: NIC summary je prázdné.");

        LogService.Info("regression", "CHECKPOINT exo-before");
        await RunExostenzaInstallPopupAsync(true);
        LogService.Info("regression", "CHECKPOINT exo-after");
        await Task.Delay(60, token);
        LogService.Info("regression", "CHECKPOINT ai-before");
        await RunAiProgressUiSmokeAsync(token);
        LogService.Info("regression", "CHECKPOINT ai-after");
        await Task.Delay(60, token);
        LogService.Info("regression", "CHECKPOINT debloat-before");
        await RunDebloatProgressUiSmokeAsync(token);
        LogService.Info("regression", "CHECKPOINT debloat-after");
        await Task.Delay(60, token);
        PerformanceTelemetryService.SnapshotMemory("regression-final");
        LogService.Info("regression", $"REGRESSION_SMOKE_OK navigationPasses={repeatedNavigationPasses}");
    }
}
