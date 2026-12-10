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

    public void UpdatePhase2(string tooltip, FanTrayState state = FanTrayState.Ok)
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
        bool ok = false;
        UpdatePhase(text, state, now, data, readded, ok);
    }
}

