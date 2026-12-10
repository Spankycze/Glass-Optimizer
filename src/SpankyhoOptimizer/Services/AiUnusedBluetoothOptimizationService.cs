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
    private const string ServiceName = "bthserv";
    private sealed record Ownership(int OriginalStart, bool WasRunning,
        bool Applied = false, bool Suppressed = false);

    private static readonly string JournalPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "SpankyhoOptimizer", "ai-unused-bluetooth-ownership.json");
    private DateTime _nextCheckUtc = DateTime.MinValue;
    private long _missingPreferenceSinceStamp;
    private bool _optedIn;
    private DateTime _nextPreferenceUtc = DateTime.MinValue;

    internal bool IsManaged { get; private set; }
    internal string LastError { get; private set; } = "";

    internal bool UserRequestsDisable()
    {
        DateTime now = DateTime.UtcNow;
        if (now < _nextPreferenceUtc && now >= _nextPreferenceUtc.AddMinutes(-2))
            return _optedIn;
        _nextPreferenceUtc = now.AddSeconds(15);
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\SpankyhoOptimizer\AI");
            object? value = key?.GetValue("DisableUnusedBluetooth");
            if (value is int choice)
            {
                // Explicit DWORD0 means restore on the next FanAgent pass.
                _missingPreferenceSinceStamp = 0;
                _optedIn = choice == 1;
            }
            else if (value is null && File.Exists(JournalPath))
            {
                // Preserve an already-owned state for a short upgrade gap;
                // no missing registry value can introduce a new mutation.
                long stamp = Stopwatch.GetTimestamp();
                if (_missingPreferenceSinceStamp == 0)
                    _missingPreferenceSinceStamp = stamp;
                _optedIn = Stopwatch.GetElapsedTime(
                    _missingPreferenceSinceStamp, stamp) < TimeSpan.FromMinutes(2);
            }
            else
            {
                _missingPreferenceSinceStamp = 0;
                _optedIn = false;
            }
        }
        catch
        {
            // If HKCU is inaccessible, do not introduce new service writes.
            _optedIn = File.Exists(JournalPath) && _optedIn;
        }
        return _optedIn;
    }

    internal string? Tick(bool enabled)
    {
        if (TickBluetoothConsentPhase(enabled)) return null;

        try
        {
            return TickBluetoothMainPhase(enabled);
        }
        catch (Exception ex)
        {
            IsManaged = false;
            LastError = ex.GetBaseException().Message;
            LogService.Error("ai-system", "Bluetooth optional service optimization failed", ex);
            return null;
        }
    }

    // Inspect REAL connected/permitted PnP children, not the always-present
    // Intel radio itself or old disconnected pairings. Failure fails closed.
    private static bool HasActiveBluetoothPeripherals()
    {
        var devices = RustNativeCore.TryGetPresentDevicesByClass("Bluetooth");
        if (devices is null)
            throw new InvalidOperationException("NativeCore Bluetooth device inventory is unavailable.");

        foreach (var device in devices)
        {
            string id = device.InstanceId;
            if (device.ProblemCode == 0 &&
                (id.StartsWith("BTHENUM", StringComparison.OrdinalIgnoreCase) ||
                 id.StartsWith("BTHLEDEVICE", StringComparison.OrdinalIgnoreCase) ||
                 id.StartsWith("BTHHFENUM", StringComparison.OrdinalIgnoreCase) ||
                 id.StartsWith("BTHHID", StringComparison.OrdinalIgnoreCase)))
                return true;
        }
        return false;
    }
}
