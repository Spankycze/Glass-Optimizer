using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void BuildGpuActionsPhase(StackPanel row)
    {
        row.Children.Add(QuickButton("Vyčistit shader cache", async () =>
        {
            try
            {
                long before = await StorageMaintenanceService.GetShaderCacheSizeAsync();
                if (before <= 0)
                {
                    ShowActionFeedback("GPU shader cache", ActionFeedbackKind.Info, "Shader cache je už prázdná.");
                    await ShowMessageAsync("GPU", "Shader cache je už prázdná.");
                    return;
                }

                if (!await ShowStyledConfirmAsync(
                    "Vyčistit GPU shader cache?",
                    $"Shader cache mají přibližně {before / 1048576d:0.0} MB. Použij jen při konkrétním problému; první start hry po vyčištění může znovu kompilovat shadery a krátce stutterovat.",
                    "Vyčistit",
                    "Zrušit",
                    "GPU / Display")) return;

                await StorageMaintenanceService.ClearShaderCachesAsync();
                long after = await StorageMaintenanceService.GetShaderCacheSizeAsync();
                long freed = Math.Max(0, before - after);
                string detail = $"Uvolněno {freed / 1048576d:0.0} MB • zbývá {after / 1048576d:0.0} MB.";
                ShowActionFeedback(
                    "GPU shader cache",
                    after == 0 ? ActionFeedbackKind.Verified : ActionFeedbackKind.Info,
                    detail);
                await ShowMessageAsync("GPU", detail);
            }
            catch (Exception ex)
            {
                LogService.Error("gpu", "Shader cache cleanup failed", ex);
                ShowActionFeedback("GPU shader cache", ActionFeedbackKind.Failed, ex.Message);
                await ShowMessageAsync("GPU", "Vyčištění shader cache selhalo: " + ex.Message);
            }
        }));

        _gpuToolsCard = BuildDashboardExpander(
            "Grafické nástroje",
            "Windows Graphics Settings • shader cache",
            row);
        AttachCachedElement(_gpuToolsCard);
    }
}
