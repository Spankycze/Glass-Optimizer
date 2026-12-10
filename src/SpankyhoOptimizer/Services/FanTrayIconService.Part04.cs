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
    // Win32 GetMessageW: positive = dispatch, zero = WM_QUIT,
    // negative = native failure. Capture the native error immediately after
    // the P/Invoke and never process an undefined MSG after failure.
    internal static bool ShouldDispatchTrayMessage(int result, int nativeError)
    {
        if (result > 0) return true;
        if (result == 0) return false;
        throw new System.ComponentModel.Win32Exception(
            nativeError, "Native fan tray GetMessageW failed.");
    }

    private void RunTrayMessageLoop()
    {
        try
        {
            while (true)
            {
                int result = GetMessageW(out Msg msg, IntPtr.Zero, 0, 0);
                // GetMessageW returns -1 for a Win32 failure and 0 only for
                // WM_QUIT. Treating both as a clean stop silently loses tray
                // diagnostics and hides broken message-pump failures.
                if (!ShouldDispatchTrayMessage(
                        result, result < 0 ? Marshal.GetLastWin32Error() : 0))
                    break;
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }
        catch (Exception ex)
        {
            // A broken UI callback must never take down fan safety control,
            // even when the diagnostics sink itself is unavailable.
            try { LogService.Error("lianli", "Fan tray UI message loop failed", ex); }
            catch { /* Always enter DisposeCore instead of crashing a worker thread. */ }
        }
        finally { DisposeCore(); }
    }

    internal static int SelectTrayIconSize(uint systemDpi)
    {
        // Select native ICO frames at the taskbar's system DPI. Windows can
        // interpolate between frames for uncommon scaling percentages.
        if (systemDpi < 96) systemDpi = 96;
        return Math.Clamp((int)Math.Round(systemDpi * 16d / 96d), 16, 48);
    }

    private static int GetTrayIconSize()
    {
        try { return SelectTrayIconSize(GetDpiForSystem()); }
        catch (EntryPointNotFoundException) { return 16; }
    }

    private IntPtr LoadBrandedStatusIcon(string fileName)
    {
        string asset = Path.Combine(AppContext.BaseDirectory, "Assets", fileName);
        return File.Exists(asset)
            ? LoadImageW(IntPtr.Zero, asset, ImageIcon, _trayIconSize, _trayIconSize, LrLoadFromFile)
            : IntPtr.Zero;
    }

    public bool TryDequeueAction(out FanTrayAction action) =>
        _actions.TryDequeue(out action);

    // FanAgent can skip constructing multiple live CPU/RPM/mode strings
    // altogether on cycles where Explorer isn't due for another tooltip.
    // A state change (including warning/error/recovery) remains immediate.
    internal bool ShouldComposeTooltip(FanTrayState state)
    {
        DateTime now = DateTime.UtcNow;
        if (!_added)
            return _shellRecoveryPending &&
                ShellRecoveryDue(now - _lastShellFailureUtc);
        if (_shellRecoveryPending)
            return ShellRecoveryDue(now - _lastShellFailureUtc);
        return NeedsTooltipCompose(_lastNotifiedTooltip != null, state,
            _lastNotifiedState, now - _lastNotifyUtc);
    }

    internal static bool ShellRecoveryDue(TimeSpan sinceFailure) =>
        sinceFailure < TimeSpan.Zero || sinceFailure >= TimeSpan.FromSeconds(15);

    internal static bool NeedsTooltipCompose(bool hasNotified, FanTrayState nextState,
        FanTrayState previousState, TimeSpan sinceLast) =>
        !hasNotified || nextState != previousState ||
        sinceLast < TimeSpan.Zero ||
        sinceLast >= TimeSpan.FromSeconds(5);

    internal static string ClipShellTooltip(string text)
    {
        // NOTIFYICONDATA.szTip has 128 UTF-16 code units including NUL.
        // Avoid cutting a high/low surrogate pair at the 127-unit boundary:
        // that would send a broken glyph to Explorer. The full card text is
        // kept separately and is never subject to this shell-only limit.
        const int maxUnits = 127;
        if (text.Length <= maxUnits)
            return text;
        int length = maxUnits;
        if (char.IsHighSurrogate(text[length - 1]) &&
            char.IsLowSurrogate(text[length]))
            length--;
        return text[..length];
    }

    internal static (string shellText, string popupText) PrepareTrayDisplayText(string? tooltip)
    {
        string full = string.IsNullOrWhiteSpace(tooltip)
            ? "Spankyho Fan Agent"
            : tooltip.Trim();
        // NOTIFYICONDATA shell text is limited to 127 characters, but custom
        // card text must retain the full CPU, fan, mode and AI information.
        return (ClipShellTooltip(full), full);
    }

    public void Update(string tooltip, FanTrayState state = FanTrayState.Ok)
    {
        if (!_added && !_shellRecoveryPending) return;

        (string text, string popupText) = PrepareTrayDisplayText(tooltip);
        string previousPopupText = Volatile.Read(ref _popupTooltip);
        FanTrayState previousState = _state;
        _state = state;
        Volatile.Write(ref _popupTooltip, popupText);
        // Redraw only a visible hover card whose content actually changed.
        // Hidden cards repaint when shown; posting into their HWND on every
        // telemetry tick otherwise wakes the UI thread for no visible work.
        if (Volatile.Read(ref _popupVisible) && _popupWindow != IntPtr.Zero &&
            (previousState != state ||
             !string.Equals(previousPopupText, popupText, StringComparison.Ordinal)))
            QueueHoverRefresh();
        DateTime now = DateTime.UtcNow;
        if (_shellRecoveryPending &&
            !ShellRecoveryDue(now - _lastShellFailureUtc))
        {
            // The fan profile/RPM worker must continue at the normal cadence;
            // only failing Explorer tray IPC has a 15-second retry budget.
            PumpMessages();
            return;
        }
        if (!_shellRecoveryPending &&
            !ShouldNotify(text, state, _lastNotifiedTooltip,
                _lastNotifiedState, now - _lastNotifyUtc))
        {
            PumpMessages();
            return;
        }

        var data = CreateData(text, state);
        bool readded = false;
        bool ok;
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

    internal static bool ShouldNotify(
        string text, FanTrayState state, string? lastText, FanTrayState lastState, TimeSpan sinceLast)
    {
        if (lastText == null || state != lastState || sinceLast < TimeSpan.Zero)
            return true;
        // Temperature and RPM fluctuate on nearly every 1–2s agent tick.
        // Do not send a Shell_NotifyIconW IPC round-trip for each tooltip
        // fluctuation. Critical Warning/Error state transitions still publish
        // immediately; ordinary readouts update no more than every 5 seconds.
        if (!string.Equals(text, lastText, StringComparison.Ordinal))
            return sinceLast >= TimeSpan.FromSeconds(5);
        // Periodic refresh keeps the icon recoverable after Explorer disruptions.
        return sinceLast >= TimeSpan.FromSeconds(45);
    }
}
