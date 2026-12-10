using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void CompleteOverviewSnapshotTextsPhase(OverviewTextRefs statusRefs, CancellationToken token, int generation, OverviewSnapshot s, TextBlock cpu, TextBlock gpu, TextBlock ram, TextBlock disk, TextBlock os, TextBlock board, TextBlock power, TextBlock network, TextBlock windows)
    {
                if (!CanPublishOverviewStatus(statusRefs, token, generation)) return;
                SetOverviewTextIfChanged(cpu, s.Cpu);
                SetOverviewTextIfChanged(gpu, s.Gpu);
                SetOverviewTextIfChanged(ram, s.Ram);
                SetOverviewTextIfChanged(disk, s.Disk);
                SetOverviewTextIfChanged(os, s.Windows.Replace(" • 26H2", "\n26H2", StringComparison.OrdinalIgnoreCase));
                SetOverviewTextIfChanged(board, s.Motherboard);
                SetOverviewTextIfChanged(power, s.PowerPlan);
                SetOverviewTextIfChanged(network, s.Network);
                SetOverviewTextIfChanged(windows, s.Windows);

                if (_cpuGauge != null) SetOverviewTextIfChanged(_cpuGauge.SecondaryText, s.Cpu);
                if (_gpuGauge != null) SetOverviewTextIfChanged(_gpuGauge.SecondaryText, s.Gpu);
                if (_latestOverviewRamSample is { } liveRam)
                    UpdateOverviewRamSummary(liveRam);
                else if (_ramGauge != null) SetOverviewTextIfChanged(_ramGauge.SecondaryText, s.Ram);
                if (_diskGauge != null) SetOverviewTextIfChanged(_diskGauge.SecondaryText, s.Disk);
                if (_overviewHardwareCpuText != null) SetOverviewTextIfChanged(_overviewHardwareCpuText, s.Cpu);
                if (_overviewHardwareGpuText != null) SetOverviewTextIfChanged(_overviewHardwareGpuText, s.Gpu);
                if (_overviewHardwareRamText != null) SetOverviewTextIfChanged(_overviewHardwareRamText, string.IsNullOrWhiteSpace(s.RamHardware) ? s.Ram : s.RamHardware);
                if (_overviewHardwareDiskText != null) SetOverviewTextIfChanged(_overviewHardwareDiskText, s.Disk);
                ApplyOverviewSystemStatus(statusRefs, "●  Systém načten");
    }

    private void CompleteOverviewHistoryTextPhase(OverviewTextRefs statusRefs, CancellationToken token, int generation, TextBlock history, string historyText)
    {
                if (!CanPublishOverviewStatus(statusRefs, token, generation)) return;
                SetOverviewTextIfChanged(history, historyText);
    }
}

