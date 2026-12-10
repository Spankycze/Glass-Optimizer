using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task SaveAiScopeAsyncPhase(Func<AiSystemRuntimeConfig, AiSystemRuntimeConfig> update, bool enable)
    {
        try
        {
            await Task.Run(async () =>
            {
                AiSystemRuntimeConfig? originalConfig = null;
                AiSystemRuntimeConfig? next = null;
                FanProfile originalProfile = FanProfileService.Load();

                try
                {
                    next = AiSystemResourceManagerService.UpdateConfig(current =>
                    {
                        originalConfig = current;
                        return update(current) with { Enabled = enable || current.Enabled };
                    });
                    AiSystemRuntimeConfig persisted = AiSystemResourceManagerService.LoadConfig();
                    if (persisted != next)
                        throw new InvalidOperationException("AI Runtime config se po zápisu neshoduje s požadovaným stavem.");

                    if (originalConfig!.TweaksEnabled && !next.TweaksEnabled)
                        await new AiTweakRuntimeService().RestoreAllAsync();
                    if (originalConfig.SecurityEnabled && !next.SecurityEnabled)
                        await new AiSecurityHardeningService().RestoreAllAsync();
                    if (originalConfig.PowerPlanEnabled && !next.PowerPlanEnabled)
                        await AdaptivePowerRuntimeService.RestoreAllAiSettingsAsync();

                    if (enable)
                    {
                        FanProfileService.Save(originalProfile with { AiSmartRuntimeEnabled = true });
                        if (!FanProfileService.Load().AiSmartRuntimeEnabled)
                            throw new InvalidOperationException("AI fan profile read-back nepotvrdil zapnutý runtime.");
                    }

                    FanProfileService.StartAgentIfNeeded();
                }
                catch
                {
                    if (originalConfig is not null && next is not null)
                    {
                        // This scope currently controls the power plan. Undo
                        // only the flags we touched if another GUI has not
                        // changed those exact flags in the meantime.
                        AiSystemResourceManagerService.UpdateConfig(current =>
                            current with
                            {
                                PowerPlanEnabled = current.PowerPlanEnabled == next.PowerPlanEnabled
                                    ? originalConfig.PowerPlanEnabled : current.PowerPlanEnabled,
                                Enabled = current.Enabled == next.Enabled
                                    ? originalConfig.Enabled : current.Enabled
                            });
                    }
                    FanProfileService.Save(originalProfile);

                    AiSystemRuntimeConfig rollbackConfig = AiSystemResourceManagerService.LoadConfig();
                    FanProfile rollbackProfile = FanProfileService.Load();
                    if ((originalConfig is not null && next is not null &&
                         rollbackConfig.PowerPlanEnabled == next.PowerPlanEnabled &&
                         next.PowerPlanEnabled != originalConfig.PowerPlanEnabled) ||
                        rollbackProfile != originalProfile)
                        throw new InvalidOperationException("AI scope rollback read-back nepotvrdil původní stav.");
                    throw;
                }
            });
            InvalidatePowerPageCache();
        }
        finally { AiScopeSaveGate.Release(); }
    }
}
