using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

// One explicitly user-authorized, reversible Windows Bluetooth service opt-out.
// Never disable the Intel radio's PnP driver or attached HID/audio peripherals.
// Runs on the existing elevated FanAgent tick, without an added UI/scheduler.
internal sealed partial class AiUnusedBluetoothOptimizationService
{

    private bool TickBluetoothConsentPhase(bool enabled)
    {
        DateTime now = DateTime.UtcNow;
        if (enabled && now < _nextCheckUtc && now >= _nextCheckUtc.AddMinutes(-2))
            return true;
        _nextCheckUtc = now.AddSeconds(45);
        if (!enabled && !File.Exists(JournalPath))
        {
            IsManaged = false;
            LastError = "";
            return true;
        }
        return false;
    }

    private string? TickBluetoothMainPhase(bool enabled)
    {
        var (setupHandled, owner, service, startMode) = TickBluetoothSetupPhase(enabled);
        if (setupHandled) return null;
        using var serviceOwner = service;
        var (restoreHandled, restoreResult) = TickBluetoothRestorePhase(enabled, owner, startMode, service);
        if (restoreHandled) return restoreResult;
        return TickBluetoothDisablePhase(owner, startMode, service);
    }
}

