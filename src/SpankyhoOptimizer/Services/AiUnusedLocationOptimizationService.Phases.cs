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

    private (bool Handled, DateTime Now, bool JournalPresent, bool Enabled) TickLocationConsentPhase(bool serviceAutomationEnabled)
    {
        DateTime now = DateTime.UtcNow;
        bool journalPresent = File.Exists(JournalPath);
        // Read the privacy permission every tick even when checking the
        // Windows SCM is throttled; permit a quick restore after Allow.
        bool denied = false;
        bool permissionReadable = false;
        try
        {
            denied = LocationGloballyDenied();
            permissionReadable = true;
        }
        catch (Exception ex)
        {
            // An unknown permission must never allow a NEW shutdown.
            LastError = "Location permission could not be read: " +
                        ex.GetBaseException().Message;
        }
        bool enabled = serviceAutomationEnabled && denied && permissionReadable;
        if (enabled && _nextCheckUtc != DateTime.MinValue &&
            now >= _nextCheckUtc.AddMinutes(-2) && now < _nextCheckUtc)
            return (true, now, journalPresent, enabled);
        _nextCheckUtc = now.AddSeconds(40);
        if (!enabled && !journalPresent)
        {
            IsManaged = false;
            if (permissionReadable) LastError = "";
            return (true, now, journalPresent, enabled);
        }
        return (false, now, journalPresent, enabled);
    }

    private string? TickLocationMainPhase(bool enabled, bool journalPresent)
    {
        var (setupHandled, owner, service, mode) = TickLocationSetupPhase(enabled, journalPresent);
        if (setupHandled) return null;
        using var serviceOwner = service;
        var (restoreHandled, restoreResult) = TickLocationRestorePhase(enabled, owner, mode, service);
        if (restoreHandled) return restoreResult;
        return TickLocationDisablePhase(owner, mode, service);
    }
}

