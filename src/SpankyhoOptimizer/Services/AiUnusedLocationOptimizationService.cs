using System;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

// User-facing geolocation is OFF in both Windows machine and user privacy
// settings. The existing elevated FanAgent may opt out ONLY lfsvc, not the
// network stack, sensors, GPS/USB devices or Windows privacy settings.
// An explicit Allow or unreadable consent always restores our owned change.
internal sealed partial class AiUnusedLocationOptimizationService
{
    private const string ServiceName = "lfsvc";
    private const string LocationConsent =
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location";
    private sealed record Ownership(int OriginalStart, bool WasRunning,
        bool Applied = false, bool Suppressed = false);
    private static readonly string JournalPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "SpankyhoOptimizer", "ai-unused-location-ownership.json");
    private DateTime _nextCheckUtc = DateTime.MinValue;

    internal bool IsManaged { get; private set; }
    internal string LastError { get; private set; } = "";

    private static bool LocationGloballyDenied()
    {
        // Deny must be positively observed in BOTH hives. Missing keys,
        // registry errors or Allow trigger restoration, never a new disable.
        using var machine = Registry.LocalMachine.OpenSubKey(LocationConsent);
        using var user = Registry.CurrentUser.OpenSubKey(LocationConsent);
        return string.Equals(Convert.ToString(machine?.GetValue("Value")), "Deny",
                   StringComparison.OrdinalIgnoreCase) &&
               string.Equals(Convert.ToString(user?.GetValue("Value")), "Deny",
                   StringComparison.OrdinalIgnoreCase);
    }

    internal string? Tick(bool serviceAutomationEnabled)
    {
        var (consentHandled, now, journalPresent, enabled) = TickLocationConsentPhase(serviceAutomationEnabled);
        if (consentHandled) return null;

        try
        {
            return TickLocationMainPhase(enabled, journalPresent);
        }
        catch (Exception ex)
        {
            IsManaged = false;
            LastError = ex.GetBaseException().Message;
            LogService.Error("ai-system", "Optional geolocation service optimization failed", ex);
            return null;
        }
    }
}
