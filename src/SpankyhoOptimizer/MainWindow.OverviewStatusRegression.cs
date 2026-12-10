using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    // Explicit regression only. Isolated snapshot values, no registry/service/tweak mutations.
    internal async Task RunOverviewStatusSmokeAsync()
    {
        await ShowSectionAsync("settings"); // Cancel real Overview callbacks before isolating the state.
        var oldRefs = _overviewTextRefs;
        var oldSystem = _overviewSystemStatusText;
        var oldDriver = _overviewDriverStatusText;
        var oldGpu = _gpuInfo;
        var oldGpuGeneration = _gpuDetectionGeneration;
        var oldSection = _section;
        var oldGauges = (_cpuGauge, _gpuGauge, _ramGauge, _diskGauge);
        var oldHardwareLabels = (_overviewHardwareCpuText, _overviewHardwareGpuText, _overviewHardwareRamText, _overviewHardwareDiskText);
        var oldActiveSignature = _overviewActiveTweaksLogSignature;
        var oldActiveLogUtc = _overviewActiveTweaksLastLogUtc;
        _cpuGauge = _gpuGauge = _ramGauge = _diskGauge = null;
        _overviewHardwareCpuText = _overviewHardwareGpuText = _overviewHardwareRamText = _overviewHardwareDiskText = null;
        var results = new List<object>();
        int failed = 0;
        var snapshot = new OverviewSnapshot("Windows fixture", "CPU fixture", "GPU fixture", "16 GB", "RAM fixture", "Board fixture", "Disk fixture", "Network fixture", "Power fixture");
        var state = new OverviewStatusSmokeState { Results = results, Snapshot = snapshot };
        try
        {
            await CheckOverviewStatusCasesAsync(state);
            await CheckOverviewStatusStaleCasesAsync(state);
        }
        finally
        {
            _overviewTextRefs = oldRefs; _overviewSystemStatusText = oldSystem; _overviewDriverStatusText = oldDriver;
            _gpuInfo = oldGpu; _gpuDetectionGeneration = oldGpuGeneration; _section = oldSection;
            (_cpuGauge, _gpuGauge, _ramGauge, _diskGauge) = oldGauges;
            (_overviewHardwareCpuText, _overviewHardwareGpuText, _overviewHardwareRamText, _overviewHardwareDiskText) = oldHardwareLabels;
            _overviewActiveTweaksLogSignature = oldActiveSignature;
            _overviewActiveTweaksLastLogUtc = oldActiveLogUtc;
        }
        await File.WriteAllTextAsync(Path.Combine(LogService.Root, "overview-status-smoke.json"), JsonSerializer.Serialize(new {
            version = typeof(MainWindow).Assembly.GetName().Version?.ToString(), utc = DateTime.UtcNow,
            passed = failed == 0, count = state.Results.Count, failures = failed, results
        }));
        if (state.Failed != 0) throw new InvalidOperationException("Overview status regression failures: " + state.Failed);
        LogService.Info("visual-qa", "OVERVIEW_STATUS_SMOKE_OK tests=" + state.Results.Count);
    }
}
