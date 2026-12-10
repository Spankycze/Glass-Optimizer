using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

// Autonomous, opt-in service optimization. No GUI switch or scheduled task.
// FanAgent owns the normal tick; a durable snapshot allows AI OFF to restore
// exactly the original Windows service startup/running state.
internal sealed partial class AiWindowsSearchOptimizationService
{
    private sealed record Ownership(int OriginalStart, bool WasRunning);
    private static readonly string OwnershipPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "SpankyhoOptimizer", "ai-wsearch-ownership.json");
    private DateTime _nextCheckUtc = DateTime.MinValue;
    private DateTime _nextPreferenceReadUtc = DateTime.MinValue;
    private bool _userRequestsDisable;
    private long _missingPreferenceSinceStamp;

    // User-scoped consent belongs to HKCU, which the normal signed FanAgent
    // reads under the same Windows account. ProgramData AI config keeps its
    // existing administrator-only ACL; never lower that protection.
    internal bool UserRequestsDisable()
    {
        DateTime now = DateTime.UtcNow;
        if (now < _nextPreferenceReadUtc && now >= _nextPreferenceReadUtc.AddMinutes(-2))
            return _userRequestsDisable;
        _nextPreferenceReadUtc = now.AddSeconds(15);
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\SpankyhoOptimizer\AI");
            object? preference = key?.GetValue("DisableWindowsSearchIndexing");
            if (preference is int value)
            {
                // Explicit DWORD 0 always restores immediately.
                _missingPreferenceSinceStamp = 0;
                _userRequestsDisable = value == 1;
            }
            else if (preference is null && File.Exists(OwnershipPath))
            {
                // A temporarily absent HKCU value during an upgrade is not
                // an explicit opt-out. Keep ONLY an already-owned service
                // for at most two minutes; persistent absence still restores.
                long stamp = Stopwatch.GetTimestamp();
                if (_missingPreferenceSinceStamp == 0)
                    _missingPreferenceSinceStamp = stamp;
                _userRequestsDisable = Stopwatch.GetElapsedTime(
                    _missingPreferenceSinceStamp, stamp) < TimeSpan.FromMinutes(2);
            }
            else
            {
                _missingPreferenceSinceStamp = 0;
                _userRequestsDisable = false;
            }
        }
        catch
        {
            // An unreadable opt-in is not permission for automatic mutation.
            _userRequestsDisable = false;
        }
        return _userRequestsDisable;
    }

    internal bool IsManaged { get; private set; }
    internal string LastError { get; private set; } = "";

    // Returns an action ONLY when the live Windows service changed.
    internal string? Tick(bool enabled)
    {
        if (TickWSearchConsentPhase(enabled)) return null;
        try
        {
            var (setupHandled, owned, service, start) = TickWSearchSetupPhase(enabled);
            if (setupHandled) return null;
            using var serviceOwner = service;
            var (restoreHandled, restoreResult) = TickWSearchRestorePhase(enabled, owned, start, service);
            if (restoreHandled) return restoreResult;
            return TickWSearchDisablePhase(owned, start, service);
        }
        catch (Exception ex)
        {
            IsManaged = false;
            LastError = ex.GetBaseException().Message;
            LogService.Error("ai-system", "Automatic Windows Search optimization failed", ex);
            return null;
        }
    }
}
