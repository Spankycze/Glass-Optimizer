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
    private void AddNicValueAdvisor(
        StackPanel host,
        string title,
        string current,
        string recommended,
        string reason,
        OptimizationAdvisorKind kind = OptimizationAdvisorKind.Test)
    {
        if (current.Equals("Unsupported", StringComparison.OrdinalIgnoreCase))
        {
            kind = OptimizationAdvisorKind.Info;
            recommended = "Driver nepodporuje";
        }
        host.Children.Add(BuildOptimizationAdvisorRow(title, current, recommended, reason, kind));
    }

    private static string ReadNicCapabilityForAdapter(IReadOnlyDictionary<string, string> caps, string title, string adapterName)
    {
        if (string.IsNullOrWhiteSpace(adapterName) ||
            !caps.TryGetValue("Adapter", out string? actual) ||
            !string.Equals(actual, adapterName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Aktivní síťový adaptér se změnil; stav původní karty nelze potvrdit. Obnovte stránku Síť.");
        return CapabilityValue(caps, title);
    }

    private static bool? NicCapabilityIsOn(string? value) => value?.Trim().ToUpperInvariant() switch
    {
        "DISABLED" or "OFF" or "NO" => false,
        "ENABLED" or "ON" or "YES" or "RX ENABLED" or "TX ENABLED" or "RX & TX ENABLED" => true,
        _ => null
    };

    private static async Task RunNicAbSafetySmokeAsync()
    {
        await RunNicAbSafetySmokeAsyncPhase();
    }

    private async Task LoadNetworkLiveStatusAsync(StackPanel live, CancellationToken token)
    {
        int generation = _navigationGeneration;
        await LoadNetworkLiveStatusAsyncPhase(live, token, generation);
    }

    private async Task ApplyNicPerformanceAsync()
    {
        string current = await PerformanceProfilesService.GetNicPerformanceSummaryAsync();
        if (!await ShowStyledConfirmAsync("NIC Max Performance", current + "\n\nSíťový adaptér se krátce restartuje a spojení může na několik sekund vypadnout.", "Použít profil", "Zrušit", "Realtek / Intel síťový profil")) return;
        int exitCode = await RunNicProgressPopupAsync();
        if (exitCode == 0)
        {
            InvalidateUiDataCache("network");
            RefreshNetworkLiveAfterMutation(_loadCts?.Token ?? _windowLifetimeCts.Token);
            if (_section == "network" && _networkAdvancedBody != null)
            {
                _networkAdvancedLoadGeneration++;
                _networkAdvancedLoadQueued = false;
                _networkAdvancedBody.Children.Clear();
                ScheduleNetworkAdvancedControls(_networkAdvancedBody);
            }
            try
            {
                string readback = await PerformanceProfilesService.GetNicTuningReadbackAsync();
                LogService.Info("NIC Max Performance completed OK");
                ShowActionFeedback("NIC Recommended", ActionFeedbackKind.Verified, "Profil byl aplikován a ověřen.");
                await ShowStyledInfoAsync("NIC Max Performance — ověřeno", readback);
            }
            catch (Exception ex)
            {
                LogService.Error("network", "NIC post-apply read-back failed", ex);
                ShowActionFeedback("NIC Recommended", ActionFeedbackKind.Failed, "Profil byl aplikován, ale finální ověření selhalo.");
                await ShowStyledInfoAsync("NIC Max Performance — ověření selhalo", ex.Message);
            }
        }
        else if (exitCode == -2)
        {
            LogService.Info("network", "NIC Max Performance was cancelled from the progress popup.");
        }
        else
        {
            LogService.Error("NIC Max Performance failed | ExitCode=" + exitCode);
            ShowActionFeedback("NIC Recommended", ActionFeedbackKind.Failed, "Profil se nepodařilo aplikovat nebo ověřit.");
        }
    }

    internal async Task RunNetworkDeferredRenderSmokeAsync()
    {
        await ShowSectionAsync("network");
        // Force navigation-generation churn while low-priority DNS and tweak
        // callbacks may still be queued. Cached hosts must recover without
        // stale callbacks clearing the new generation's queue ownership.
        for (int hop = 0; hop < 3; hop++)
        {
            await ShowSectionAsync("settings");
            await ShowSectionAsync("network");
        }
        int expectedTweaks = _tweaks.Count;
        await RunNetworkDeferredRenderSmokeAsyncPhase(expectedTweaks);
    }
}
