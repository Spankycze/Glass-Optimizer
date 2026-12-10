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

    private async Task SaveAiMasterAsyncPhase(bool enable)
    {
        try
        {
            await Task.Run(async () =>
            {
                FanProfile originalProfile = FanProfileService.Load();
                AiSystemRuntimeConfig? originalConfig = null;
                bool restoreStarted = false;
                try
                {
                    FanProfileService.Save(originalProfile with { AiSmartRuntimeEnabled = enable });
                    AiSystemResourceManagerService.UpdateConfig(current =>
                    {
                        originalConfig = current;
                        return current with { Enabled = enable };
                    });

                    FanProfile persistedProfile = FanProfileService.Load();
                    AiSystemRuntimeConfig persistedConfig = AiSystemResourceManagerService.LoadConfig();
                    if (persistedProfile.AiSmartRuntimeEnabled != enable || persistedConfig.Enabled != enable)
                        throw new InvalidOperationException("AI master read-back nepotvrdil požadovaný stav.");

                    if (!enable)
                    {
                        restoreStarted = true;
                        await AiSystemResourceManagerService.RestoreAllNowAsync();
                    }

                    FanProfileService.StartAgentIfNeeded();
                }
                catch
                {
                    if (!enable && restoreStarted)
                    {
                        // A partial restore MUST NOT reactivate the AI after
                        // its master switch has been durably turned off.
                        // Keep the OFF state; restore attempts are tracked
                        // in the ownership journal and can be retried.
                        if (AiSystemResourceManagerService.LoadConfig().Enabled ||
                            FanProfileService.Load().AiSmartRuntimeEnabled)
                            throw new InvalidOperationException(
                                "Obnova AI nebyla úplná a nelze potvrdit vypnuté AI řízení.");
                        throw;
                    }

                    FanProfileService.Save(originalProfile);
                    if (originalConfig is not null)
                    {
                        // Undo only our master flag. Never overwrite a
                        // different AI scope saved by another GUI meantime.
                        AiSystemResourceManagerService.UpdateConfig(current =>
                            current.Enabled == enable
                                ? current with { Enabled = originalConfig.Enabled }
                                : current);
                    }
                    FanProfile rollbackProfile = FanProfileService.Load();
                    AiSystemRuntimeConfig rollbackConfig = AiSystemResourceManagerService.LoadConfig();
                    if (rollbackProfile != originalProfile ||
                        (originalConfig is not null &&
                         rollbackConfig.Enabled != originalConfig.Enabled))
                        throw new InvalidOperationException("AI master rollback read-back nepotvrdil původní stav.");
                    throw;
                }
            });
            InvalidatePowerPageCache();
        }
        finally { AiScopeSaveGate.Release(); }
    }
}
