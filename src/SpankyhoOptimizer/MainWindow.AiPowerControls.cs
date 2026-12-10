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
    private StackPanel? _aiPowerControlsHost;
    private readonly AiPowerControlsRefreshState _aiPowerControlsRefreshState = new();
    private readonly AiPowerDetailsSnapshotCache _aiPowerDetailsSnapshotCache = new();
    // Retain just the controls needed for in-place status updates while the
    // same Power page and toggle setting stay current.
    private sealed record AiPowerLiveView(
        StackPanel Host, bool ToggleEnabled, TextBlock Status, TextBlock Pressure,
        Expander Disclosure, Func<bool> IsDetailsLoading, Func<bool> IsDetailsLoaded);
    private AiPowerLiveView? _aiPowerLiveView;

    private static string AiPowerEvidenceText(string? eppEvidence) =>
        "Automatické režimy Idle / Balanced / Performance. " +
        (eppEvidence ?? "") + " " +
        "AI upravuje hodnoty pouze ve vlastním Spankyho plánu.";

    private static readonly SemaphoreSlim AiScopeSaveGate = new(1, 1);

    private async Task SaveAiMasterAsync(bool enable)
    {
        await AiScopeSaveGate.WaitAsync();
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

    // The persisted FanProfile and AI config may be on a slow/profile-locked
    // volume. Never synchronously read those JSON files on WinUI dispatcher
    // in either success or rollback/error paths of the master toggle.
    private static Task<bool> ReadAiMasterPersistedAsync() => Task.Run(() =>
    {
        FanProfile profile = FanProfileService.Load();
        AiSystemRuntimeConfig config = AiSystemResourceManagerService.LoadConfig();
        return profile.AiSmartRuntimeEnabled && config.Enabled;
    });

    private async Task SaveAiMasterToggleVerifiedAsync(ToggleSwitch toggle)
    {
        if (!toggle.IsEnabled) return;
        bool requested = toggle.IsOn;
        toggle.IsEnabled = false;
        try
        {
            await SaveAiMasterAsync(requested);
            bool actual = await ReadAiMasterPersistedAsync();
            if (actual != requested)
                throw new InvalidOperationException($"AI System Runtime read-back nesouhlasí. Požadováno={requested}, skutečnost={actual}.");
            if (toggle.IsOn != actual) toggle.IsOn = actual;
            LogService.Info("ai-runtime", $"AI_MASTER_TOGGLE_OK requested={requested} actual={actual}");
        }
        catch (Exception ex)
        {
            bool? actual = null;
            try { actual = await ReadAiMasterPersistedAsync(); }
            catch (Exception readEx)
            {
                LogService.Error("ai-runtime", "AI master failure read-back failed", readEx);
            }
            // If neither settings file can be read reliably, revert the
            // visible request rather than advertise unverified success.
            bool visualState = actual ?? !requested;
            if (toggle.IsOn != visualState) toggle.IsOn = visualState;
            LogService.Error("ai-runtime",
                $"AI_MASTER_TOGGLE_FAIL requested={requested} actual={(actual.HasValue ? actual.Value.ToString() : "UNKNOWN")}", ex);
            await ShowMessageAsync("AI System Runtime",
                actual.HasValue ? ex.Message :
                "Stav AI se nepodařilo ověřit z uložených nastavení. " + ex.Message);
        }
        finally
        {
            toggle.IsEnabled = true;
        }
    }

    private async Task SaveAiScopeAsync(Func<AiSystemRuntimeConfig, AiSystemRuntimeConfig> update, bool enable)
    {
        await AiScopeSaveGate.WaitAsync();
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

    private void RenderAiPowerDetails(
        StackPanel details, AiPowerDetailsSnapshot snapshot, string? eppEvidence)
    {
        details.Children.Clear();
        details.Children.Add(new TextBlock
        {
            Text = AiPowerEvidenceText(eppEvidence),

            FontSize = 11,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });
        details.Children.Add(new TextBlock
        {
            Text = snapshot.ManagedSummary,
            FontSize = 11,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });
        details.Children.Add(new TextBlock
        {
            Text = snapshot.SystemSummary,
            FontSize = 11,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });
    }
}
