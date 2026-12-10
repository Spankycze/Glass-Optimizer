using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private bool _powerProfileRunning;
    private StackPanel? _networkAdvancedBody;
    private bool _networkAdvancedLoadQueued;
    private int _networkAdvancedLoadGeneration;


    private async Task ApplyPerformancePowerAsync()
    {
        if (_powerProfileRunning) return;
        _powerProfileRunning = true;
        try
        {
            LogService.Info("POWER_RECOMMENDED_PROGRESS_START");
            int exitCode = await RunPowerProfileProgressPopupAsync();
            if (exitCode == -2)
            {
                LogService.Info("power", "Power Recommended was cancelled from the progress popup.");
                InvalidatePowerPageCache();
                PowerPlanStateService.InvalidateCache();
                try
                {
                    await PowerPlanStateService.ReadAsync(forceRefresh: true);
                }
                catch (Exception ex)
                {
                    LogService.Error("power", "Power cancel reconcile read-back failed", ex);
                }
                if (_section == "power")
                    await ShowSectionAsync("power");
                return;
            }
            if (exitCode != 0)
            {
                LogService.Error("Power Recommended progress finished with ExitCode=" + exitCode);
                InvalidatePowerPageCache();
                PowerPlanStateService.InvalidateCache();
                try
                {
                    await PowerPlanStateService.ReadAsync(forceRefresh: true);
                }
                catch (Exception ex)
                {
                    LogService.Error("power", "Power failed-apply reconcile read-back failed", ex);
                }
                if (_section == "power")
                    await ShowSectionAsync("power");
                return;
            }
            InvalidatePowerPageCache();
            PowerPlanStateService.InvalidateCache();
            var verify = await PowerPlanStateService.ReadAsync(forceRefresh: true);
            var state = EvaluateCriticalPowerState(verify);
            if (!state.ActiveOk || state.Drift > 0)
            {
                string detail = $"Aktivní plán: {verify.ActivePlan} • critical drift: {state.Drift}/{state.Total}";
                LogService.Error("POWER_RECOMMENDED_VERIFY_FAIL " + detail);
                ShowActionFeedback("Power Plan", ActionFeedbackKind.Failed, detail);
            }
            else
            {
                ShowActionFeedback("Power Plan", ActionFeedbackKind.Verified,
                    $"Spankyho Performance je aktivní • ověřeno {state.Total}/{state.Total}.");
            }
            if (_section == "power")
            {
                await Task.Delay(80);
                await ShowSectionAsync("power");
            }
            LogService.Info($"POWER_RECOMMENDED_PROGRESS_OK active={state.ActiveOk} criticalDrift={state.Drift}/{state.Total}");
        }
        catch (Exception ex)
        {
            LogService.Error("Hardware Max Performance UI failed", ex);
            ShowActionFeedback("Power Plan", ActionFeedbackKind.Failed, ex.Message);
            await ShowMessageAsync("Power Plan", "Akci se nepodařilo dokončit: " + ex.Message);
        }
        finally { _powerProfileRunning = false; }
    }

    internal async Task ShowPowerPreviewAsync()
    {
        _section = "power";
        await ShowSectionAsync("power");
        LogService.Info("POWER_PREVIEW_READY");
    }

    internal async Task RunPowerRenderSmokeAsync()
    {
        var sw = await RunPowerRenderWarmPhaseAsync();
        await RunPowerCachePhaseAsync();
        await RunPowerBouncePhaseAsync(sw);
    }


}
