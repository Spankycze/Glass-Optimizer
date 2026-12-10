using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService
{

    private void UpdatePhase(string text, FanTrayState state, DateTime now, NotifyIconData data, bool readded, bool ok)
    {
        if (_shellRecoveryPending)
        {
            // Explorer can restart and forget our existing tray registration.
            // Re-register first, but permit MODIFY if it already exists.
            readded = Shell_NotifyIconW(NimAdd, ref data);
            ok = readded || (_added && Shell_NotifyIconW(NimModify, ref data));
        }
        else
        {
            ok = Shell_NotifyIconW(NimModify, ref data);
            if (!ok)
            {
                // One immediate self-healing attempt, then back off. Never
                // hammer Explorer and log on every 1.5-second fan RPM tick.
                readded = Shell_NotifyIconW(NimAdd, ref data);
                ok = readded;
            }
        }

        if (ok)
        {
            if (readded)
            {
                data.uTimeoutOrVersion = NotifyIconVersion4;
                _ = Shell_NotifyIconW(NimSetVersion, ref data);
            }
            _added = true;
            _shellRecoveryPending = false;
            _lastNotifiedTooltip = text;
            _lastNotifiedState = state;
            _lastNotifyUtc = now;
            if (!_firstUpdateLogged)
            {
                // The registry entry often appears after initial NIM_ADD.
                // Promote once when the first real live RPM/temperature is sent.
                TryPromoteSelfIcon();
                _firstUpdateLogged = true;
                LogService.Info("lianli", $"FAN_TRAY_READY tooltip={text}");
            }
        }
        else
        {
            // Windows may temporarily reject notifications or our hidden
            // tray HWND may be unavailable; keep fan control independent.
            _shellRecoveryPending = true;
            _lastShellFailureUtc = now;
            if (_lastShellFailureLoggedUtc == default ||
                now < _lastShellFailureLoggedUtc ||
                now - _lastShellFailureLoggedUtc >= TimeSpan.FromMinutes(1))
            {
                _lastShellFailureLoggedUtc = now;
                LogService.Error("lianli",
                    "Fan tray icon update failed; retrying with 15s backoff.");
            }
        }

        PumpMessages();
    }
}
