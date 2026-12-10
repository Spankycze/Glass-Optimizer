using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService : IDisposable
{
    internal static string RunNotificationDedupSmoke()
    {
        if (SelectTrayIconSize(96) != 16 || SelectTrayIconSize(144) != 24 ||
            SelectTrayIconSize(192) != 32 || SelectTrayIconSize(288) != 48)
            throw new InvalidOperationException("Tray DPI scaling regression.");
        if (ShellRecoveryDue(TimeSpan.Zero) ||
            ShellRecoveryDue(TimeSpan.FromSeconds(1)) ||
            ShellRecoveryDue(TimeSpan.FromSeconds(14)) ||
            !ShellRecoveryDue(TimeSpan.FromSeconds(15)) ||
            !ShellRecoveryDue(TimeSpan.FromSeconds(60)) ||
            !ShellRecoveryDue(TimeSpan.FromSeconds(-1)))
            throw new InvalidOperationException(
                "Fan tray Shell_NotifyIcon recovery retry interval regressed.");
        if (FormatCpuTrayValue("CPU 51°C") != "51°C" ||
            FormatCpuTrayValue(" CPU —°C ") != "—" ||
            FormatCpuTrayValue(null) != "—")
            throw new InvalidOperationException("Tray CPU caption duplicated or missing-value fallback regressed.");
        string[]? fourFanSpeeds = ParseFanRpmValues("Fan 1200/1300/1400/1500 RPM");
        if (fourFanSpeeds == null || fourFanSpeeds.Length != 4 ||
            fourFanSpeeds[0] != "1200" || fourFanSpeeds[3] != "1500" ||
            ParseFanRpmValues("RPM —") != null ||
            ParseFanRpmValues("Fan 1200/no/1400 RPM") != null ||
            ParseFanRpmValues("Fan 1200/1300/1400/1500/1600 RPM") != null)
            throw new InvalidOperationException("Fan tray four-channel rendering parser regressed.");
        string longTrayText = "CPU 45°C • Fan 1000/1100/1200/1300 RPM • AUTO • " + new string('A', 128);
        (string clippedShell, string intactPopup) = PrepareTrayDisplayText(longTrayText);
        if (ClipShellTooltip(longTrayText).Length != 127 ||
            ClipShellTooltip("Short tooltip") != "Short tooltip")
            throw new InvalidOperationException("Explorer recovery shell tooltip clipping regressed.");
        string boundaryEmoji = new string('A', 126) + "🔧" + "B";
        (string shellEmoji, string popupEmoji) = PrepareTrayDisplayText(boundaryEmoji);
        if (shellEmoji.Length != 126 || shellEmoji != new string('A', 126) ||
            popupEmoji != boundaryEmoji ||
            ClipShellTooltip(new string('A', 125) + "🔧" + "B").Length != 127)
            throw new InvalidOperationException("Shell tooltip split UTF-16 surrogate pair.");
        if (clippedShell.Length != 127 || intactPopup != longTrayText ||
            PrepareTrayDisplayText("  CPU 42°C  ").popupText != "CPU 42°C" ||
            PrepareTrayDisplayText(" ").popupText != "Spankyho Fan Agent")
            throw new InvalidOperationException("Fan tray shell text truncated the full hover card telemetry.");
        if (HoverRetryDue(TimeSpan.Zero) ||
            HoverRetryDue(TimeSpan.FromSeconds(59)) ||
            !HoverRetryDue(TimeSpan.FromSeconds(60)) ||
            !HoverRetryDue(TimeSpan.FromSeconds(-1)))
            throw new InvalidOperationException("Fan tray hover failure recovery backoff regressed.");
        _ = RunHoverPositionSmoke();
        if (!NeedsHoverReposition(WmDisplayChange) ||
            !NeedsHoverReposition(WmSettingChange) ||
            !NeedsHoverReposition(WmDpiChanged) ||
            NeedsHoverReposition(WmMouseMove))
            throw new InvalidOperationException("Tray popup display-change positioning regression.");
        if (!IsHoverOpenMessage((int)NinPopupOpen) ||
            !IsHoverOpenMessage((int)WmMouseMove) ||
            IsHoverOpenMessage((int)NinPopupClose) ||
            !IsHoverCloseMessage((int)NinPopupClose) ||
            IsHoverCloseMessage((int)NinPopupOpen))
            throw new InvalidOperationException("Fan tray hover card event routing regressed.");
        if (!ShouldNotify("1620 RPM", FanTrayState.Ok, null, FanTrayState.Ok, TimeSpan.Zero) ||
            ShouldNotify("1620 RPM", FanTrayState.Ok, "1620 RPM", FanTrayState.Ok, TimeSpan.FromSeconds(1)) ||
            ShouldNotify("1700 RPM", FanTrayState.Ok, "1620 RPM", FanTrayState.Ok, TimeSpan.FromSeconds(1)) ||
            !ShouldNotify("1700 RPM", FanTrayState.Ok, "1620 RPM", FanTrayState.Ok, TimeSpan.FromSeconds(5)) ||
            !ShouldNotify("1620 RPM", FanTrayState.Error, "1620 RPM", FanTrayState.Ok, TimeSpan.FromSeconds(1)) ||
            !ShouldNotify("1620 RPM", FanTrayState.Warning, "1620 RPM", FanTrayState.Ok, TimeSpan.FromSeconds(1)) ||
            !ShouldNotify("1620 RPM", FanTrayState.Ok, "1620 RPM", FanTrayState.Ok, TimeSpan.FromSeconds(46)) ||
            !ShouldNotify("1700 RPM", FanTrayState.Ok, "1620 RPM", FanTrayState.Ok, TimeSpan.FromSeconds(-1)))
            throw new InvalidOperationException("Tray dedup policy regression.");
        // A real changing tooltip every second previously caused one Explorer
        // modification per tick. Count pure policy decisions, never send IPC.
        const int seconds = 120;
        int oldSends = seconds;
        int newSends = 0;
        string? last = null;
        DateTime lastUtc = DateTime.MinValue;
        DateTime start = new(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < seconds; i++)
        {
            string current = $"{1600 + i} RPM";
            DateTime time = start.AddSeconds(i);
            if (!ShouldNotify(current, FanTrayState.Ok, last, FanTrayState.Ok, time - lastUtc))
                continue;
            last = current;
            lastUtc = time;
            newSends++;
        }
        if (newSends != 24 ||
            !NeedsTooltipCompose(false, FanTrayState.Ok, FanTrayState.Ok, TimeSpan.Zero) ||
            NeedsTooltipCompose(true, FanTrayState.Ok, FanTrayState.Ok, TimeSpan.FromSeconds(1)) ||
            !NeedsTooltipCompose(true, FanTrayState.Ok, FanTrayState.Ok, TimeSpan.FromSeconds(5)) ||
            !NeedsTooltipCompose(true, FanTrayState.Warning, FanTrayState.Ok, TimeSpan.FromMilliseconds(10)) ||
            !NeedsTooltipCompose(true, FanTrayState.Error, FanTrayState.Warning, TimeSpan.FromMilliseconds(10)) ||
            !NeedsTooltipCompose(true, FanTrayState.Ok, FanTrayState.Error, TimeSpan.FromMilliseconds(10)) ||
            !NeedsTooltipCompose(true, FanTrayState.Ok, FanTrayState.Ok, TimeSpan.FromSeconds(-1)))
            throw new InvalidOperationException($"Tray tooltip IPC/composition budget regressed: {newSends}.");
        int composed = 0;
        lastUtc = DateTime.MinValue;
        bool hasLast = false;
        for (int i = 0; i < seconds; i++)
        {
            DateTime t = start.AddSeconds(i);
            if (!NeedsTooltipCompose(hasLast, FanTrayState.Ok, FanTrayState.Ok, t - lastUtc))
                continue;
            lastUtc = t;
            hasLast = true;
            composed++;
        }
        if (composed != 24)
            throw new InvalidOperationException($"Tray string composition budget regressed: {composed}.");
        int pendingRefresh = 0, scheduled = 0;
        for (int i = 0; i < 10000; i++)
            if (TryAcquireHoverRefreshSlot(ref pendingRefresh, 9))
                scheduled++;
        if (scheduled != 1)
            throw new InvalidOperationException("Tray redraw message coalescing regressed.");
        // Hidden/reopened popup: stale generation 9 MUST NOT acknowledge the
        // replacement frame in generation 10.
        if (!TryAcknowledgeHoverRefreshSlot(ref pendingRefresh, 9) ||
            !TryAcquireHoverRefreshSlot(ref pendingRefresh, 10) ||
            TryAcknowledgeHoverRefreshSlot(ref pendingRefresh, 9) ||
            pendingRefresh != 10 ||
            !TryAcknowledgeHoverRefreshSlot(ref pendingRefresh, 10) ||
            !TryAcquireHoverRefreshSlot(ref pendingRefresh, 10))
            throw new InvalidOperationException("Tray redraw epoch guard regressed.");
        return $"FAN_TRAY_DEDUP_SMOKE_OK same=skip changed=5s warning=immediate error=immediate refresh=46s " +
            $"simulatedSeconds={seconds} baselineShellCalls={oldSends} throttledShellCalls={newSends} " +
            $"baselineFormats={seconds} throttledFormats={composed}";
    }

    public void PumpMessages()
    {
        if (_ownerMessageThread != null &&
            Environment.CurrentManagedThreadId != _ownerManagedThreadId) return;
        while (PeekMessageW(out Msg msg, IntPtr.Zero, 0, 0, PmRemove))
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }
    }

    // Never let a managed error escape the delegate invoked by user32.dll.
    // Apart from context-menu/profile failures, hover-close, DPI updates,
    // Explorer registration and left-click callbacks can all fault too.
    internal static IntPtr InvokeTrayWindowProcedureSafely(
        Func<IntPtr> callback, Action<Exception> reportError)
    {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(reportError);
        try { return callback(); }
        catch (Exception ex)
        {
            try { reportError(ex); }
            catch { /* Never throw a secondary diagnostics error into user32. */ }
            return IntPtr.Zero;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam) =>
        InvokeTrayWindowProcedureSafely(
            () => WndProcCore(hwnd, message, wParam, lParam),
            ex => LogService.Error(
                "lianli", $"Fan tray HWND callback failed message=0x{message:X}", ex));


}
