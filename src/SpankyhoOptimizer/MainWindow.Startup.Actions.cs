using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using Microsoft.Win32;
using SpankyhoOptimizer.Services;
using SpankyhoOptimizer.ViewModels;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private async Task ToggleStartupRowAsync(StartupRowViewModel vm, bool enabled)
    {
        StartupEntry before = vm.Source;
        if (before.Enabled == enabled) return;

        vm.BeginBusy();
        try
        {
            await StartupManagerService.SetEnabledAsync(before, enabled);
            StartupEntry updated;
            if (before.SourceKind.Equals("StartupFolder", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(before.SourceId))
            {
                string fileName = Path.GetFileName(before.SourceId);
                string newPath = enabled
                    ? Path.Combine(before.RunPath, fileName)
                    : Path.Combine(before.RunPath, "SpankyhoDisabled", fileName);
                updated = before with
                {
                    Enabled = enabled,
                    SourceId = newPath,
                    FilePath = newPath,
                    Command = newPath
                };
            }
            else
            {
                updated = before with { Enabled = enabled };
            }

            vm.Confirm(updated);
            InvalidateStartupPageCache();
            ShowActionFeedback("Po spuštění", ActionFeedbackKind.Verified, $"{updated.Name}: {(enabled ? "zapnuto" : "vypnuto")}");
        }
        catch (Exception ex)
        {
            LogService.Error("startup", $"Startup toggle failed: {before.Name}", ex);
            vm.Revert(before.Enabled);
            ShowActionFeedback("Po spuštění", ActionFeedbackKind.Failed, ex.Message);
        }
    }

    private async Task DeleteStartupRowAsync(StartupRowViewModel vm)
    {
        StartupEntry item = vm.Source;
        if (!await ShowStyledConfirmAsync(
                "Odstranit ze spuštění?",
                $"{item.Name}\n\nAplikace zůstane nainstalovaná, ale už se nebude spouštět při přihlášení. Tuto akci nelze vrátit tlačítkem Zpět.",
                "Odstranit", "Zrušit", "Po spuštění"))
            return;

        vm.BeginBusy();
        try
        {
            LogService.Info("startup", $"STARTUP_DELETE_REQUEST name={item.Name} kind={item.SourceKind}");
            await StartupManagerService.DeleteAsync(item, _windowLifetimeCts.Token);
            StartupManagerService.InvalidateCache(invalidateTaskScheduler: true);
            InvalidateStartupPageCache();
            LogService.Info("startup", $"STARTUP_DELETE_OK name={item.Name} kind={item.SourceKind}");
            ShowActionFeedback("Po spuštění", ActionFeedbackKind.Verified,
                $"{item.Name}: odstraněno ze spuštění");
            await ShowSectionAsync("startup");
        }
        catch (Exception ex)
        {
            LogService.Error("startup", $"Startup delete failed: {item.Name}", ex);
            vm.Revert(item.Enabled);
            ShowActionFeedback("Po spuštění", ActionFeedbackKind.Failed, ex.Message);
        }
    }
}
