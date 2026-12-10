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
        await SaveAiMasterAsyncPhase(enable);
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
        await SaveAiScopeAsyncPhase(update, enable);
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