using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void RenderStorageAdvisorRowsPhasePhase(StackPanel host, StorageOptimizationSnapshot s)
    {
        string scheduled = s.ScheduledOptimizeEnabled switch
        {
            true => "ON",
            false => "OFF",
            _ => "Nezjištěno"
        };
        host.Children.Add(BuildOptimizationAdvisorRow(
            "Scheduled Optimize Drives",
            scheduled,
            "ON",
            "Windows na SSD provádí správnou údržbu/TRIM; vypínat ScheduledDefrag plošně není doporučené.",
            s.ScheduledOptimizeEnabled == true
                ? OptimizationAdvisorKind.Ok
                : s.ScheduledOptimizeEnabled == false
                    ? OptimizationAdvisorKind.Recommended
                    : OptimizationAdvisorKind.Info));

        host.Children.Add(BuildOptimizationAdvisorRow(
            "NTFS 8.3 names",
            s.EightDotThreeText,
            "TEST / kompatibilita",
            "Starší instalátory a aplikace mohou 8.3 názvy potřebovat, proto se tato hodnota nikdy nemění automaticky.",
            OptimizationAdvisorKind.Test));

        host.Children.Add(BuildOptimizationAdvisorRow(
            "Write cache / buffer flushing",
            s.WriteCacheText,
            "Ponechat Windows / driver",
            "Optimizer nebude vypínat write-cache buffer flushing; při výpadku napájení by to mohlo zvýšit riziko ztráty dat.",
            OptimizationAdvisorKind.Info));
    }
}
