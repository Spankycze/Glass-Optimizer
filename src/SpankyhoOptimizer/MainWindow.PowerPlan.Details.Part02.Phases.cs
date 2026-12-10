using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task VerifyAndRepairPowerGuardAsyncPhase(PowerPlanSnapshot snapshot, TextBlock statusText, int generation, string? targetGuid)
    {
        try
        {
            var status = await PowerPlanGuardService.ReadStatusAsync(
                targetGuid, _windowLifetimeCts.Token);
            bool targetActive = string.Equals(
                snapshot.ActiveGuid, targetGuid, StringComparison.OrdinalIgnoreCase);
            bool guardArmed =
                string.Equals(status.ConfiguredGuid, targetGuid, StringComparison.OrdinalIgnoreCase) &&
                (status.LogonConfigured || status.BootConfigured);

            if (targetActive && (!status.LogonConfigured || !status.BootConfigured))
            {
                await PowerPlanGuardService.EnsureAsync(targetGuid, _windowLifetimeCts.Token);
                status = await PowerPlanGuardService.ReadStatusAsync(
                    targetGuid, _windowLifetimeCts.Token);
                LogService.Info("power",
                    $"POWER_AUTO_GUARD_REPAIRED active=true boot={status.BootConfigured} logon={status.LogonConfigured}");
            }
            else if (!targetActive && guardArmed)
            {
                await PowerPlanGuardService.EnsureAsync(targetGuid, _windowLifetimeCts.Token);
                long guardRunCursor = await PowerPlanGuardService.RunNowAsync(
                    targetGuid, _windowLifetimeCts.Token);
                await Task.Delay(1100, _windowLifetimeCts.Token);
                PowerPlanStateService.InvalidateCache();
                var repaired = await PowerPlanStateService.ReadAsync(
                    _windowLifetimeCts.Token, forceRefresh: true);
                targetActive = string.Equals(
                    repaired.ActiveGuid, targetGuid, StringComparison.OrdinalIgnoreCase);
                status = await PowerPlanGuardService.ReadStatusAsync(
                    targetGuid, _windowLifetimeCts.Token,
                    minimumStatusRecordOffset: guardRunCursor);

                LogService.Info("power",
                    $"POWER_AUTO_GUARD_RESTORE active={targetActive} boot={status.BootConfigured} logon={status.LogonConfigured}");

                if (targetActive && generation == _navigationGeneration && _section == "power")
                {
                    InvalidatePowerPageCache();
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (generation == _navigationGeneration && _section == "power")
                            SafeTaskService.Forget(
                                ShowSectionAsync("power"),
                                "power",
                                "Refresh auto-restored power plan");
                    });
                }
            }

            if (generation != _navigationGeneration || _section != "power" || statusText.Parent == null) return;

            string activeText = targetActive ? "plán aktivní" : "jiný plán aktivní";
            string bootText = status.BootConfigured ? "po startu OK" : "po startu chybí";
            string logonText = status.LogonConfigured ? "po přihlášení OK" : "po přihlášení chybí";
            string lastText = status.LastRunOk
                ? "poslední kontrola OK"
                : status.LastResult;

            statusText.Text =
                $"Auto-ověření: {activeText} • {bootText} • {logonText} • {lastText}";
            statusText.Foreground =
                targetActive && status.BootConfigured && status.LogonConfigured
                    ? SuccessBrush()
                    : WarningBrush();
        }
        catch (Exception ex)
        {
            LogService.Error("power", "Automatic power guard verification failed", ex);
            if (_section == "power")
            {
                statusText.Text = "Auto-ověření Power Planu selhalo: " + ex.Message;
                statusText.Foreground = WarningBrush();
            }
        }
    }
}
