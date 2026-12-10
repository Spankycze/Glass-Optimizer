using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

// A lightweight native popup: no WinUI initialization or additional process
// in the long-running fan safety RuntimeHost. It shares the tray's HWND thread.

public sealed partial class FanTrayIconService
{
    private const uint WmTrayShutdown = 0x8000 + 79;
    private const uint WmPopupRefresh = 0x8000 + 80;
    private const uint WmMouseMove = 0x0200;
    private const uint WmDisplayChange = 0x007E;
    private const uint WmSettingChange = 0x001A;
    private const uint WmDpiChanged = 0x02E0;
    private const uint NinPopupOpen = 0x0406;
    private const uint NinPopupClose = 0x0407;
    private const uint WmPaint = 0x000F;
    private const uint WmEraseBackground = 0x0014;
    private const uint WmNcHitTest = 0x0084;
    private const uint WsPopup = 0x80000000;
    private const uint WsExTopmost = 0x00000008;
    private const uint WsExToolWindow = 0x00000080;
    private const uint WsExNoActivate = 0x08000000;
    private const uint WsExLayered = 0x00080000;
    private const uint LwaAlpha = 0x00000002;
    // Opaque Windows 11 dark surface keeps desktop text out of the readings.
    // Keep bright status text in its small badge, never as full-width rails.
    private const byte TrayGlassOpacity = 255;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const int SwHide = 0;
    private const int DtSingleLine = 0x0020;
    private const int DtVCenter = 0x0004;
    private const int DtEndEllipsis = 0x8000;
    private const int DtNoPrefix = 0x0800;
    private const int DtFlags = DtSingleLine | DtVCenter | DtEndEllipsis | DtNoPrefix;
    private const int HtTransparent = -1;
    private const int MonitorDefaultNearest = 2;
    private const uint SrcCopy = 0x00CC0020;

    private string _popupTooltip = "CPU — • Fan — RPM • AUTO • AI —";
    private IntPtr _popupWindow;
    private WindowProc? _popupWndProc;
    private IntPtr _popupOriginalWndProc;
    private IntPtr _popupHeaderFont;
    private IntPtr _popupBodyFont;
    private int _popupFontWidth;
    private bool _popupVisible;
    private bool _popupFailureLogged;
    private DateTime _popupFailureUtc;
    private uint _taskbarCreatedMessage;

    internal static bool HoverRetryDue(TimeSpan elapsed) =>
        elapsed < TimeSpan.Zero || elapsed >= TimeSpan.FromSeconds(60);

    private void RecordHoverFailure(string message, Exception ex)
    {
        _popupFailureLogged = true;
        _popupFailureUtc = DateTime.UtcNow;
        // Error handling must itself be safe: a failing ShowWindow/GDI
        // teardown must not escape the catch path of PopupWndProc/hover open.
        // Log the ORIGINAL failure even if the cleanup and its logger fail.
        ReportHoverFailureSafely(
            HideHoverPopup,
            cleanupError => LogService.Error(
                "lianli", "Fan tray hover recovery cleanup failed", cleanupError),
            () => LogService.Error("lianli", message, ex));
    }

    internal static void ReportHoverFailureSafely(
        Action hideHover, Action<Exception> reportCleanupError,
        Action reportOriginalError)
    {
        ArgumentNullException.ThrowIfNull(reportOriginalError);
        _ = TryTrayCleanupSafely(hideHover, reportCleanupError);
        try { reportOriginalError(); }
        catch { /* Failed diagnostics must not escape a native callback. */ }
    }

    private void TryShowHoverPopup()
    {
        if (_popupFailureLogged &&
            !HoverRetryDue(DateTime.UtcNow - _popupFailureUtc)) return;
        // Retry once per minute after transient shell/GDI failures rather than
        // hiding the hover card permanently until the FanAgent is restarted.
        _popupFailureLogged = false;
        try { ShowHoverPopup(); }
        catch (Exception ex) { RecordHoverFailure("Fan tray hover popup unavailable", ex); }
    }

    internal static bool IsHoverOpenMessage(int message) =>
        message is (int)NinPopupOpen or (int)WmMouseMove;

    internal static bool IsHoverCloseMessage(int message) =>
        message == (int)NinPopupClose;

    internal static bool NeedsHoverReposition(uint message) =>
        message is WmDisplayChange or WmSettingChange or WmDpiChanged;

    private void ReRegisterAfterExplorerRestart()
    {
        // Explorer loses every tray registration on restart, even when the
        // original Shell_NotifyIconW call returned success.
        var data = CreateData(Volatile.Read(ref _popupTooltip), _state);
        _added = Shell_NotifyIconW(NimAdd, ref data);
        if (_added)
        {
            data.uTimeoutOrVersion = NotifyIconVersion4;
            _ = Shell_NotifyIconW(NimSetVersion, ref data);
            _shellRecoveryPending = false;
            _lastNotifiedTooltip = null;
            TryPromoteSelfIcon();
        }
        else
        {
            _shellRecoveryPending = true;
            _lastShellFailureUtc = DateTime.UtcNow.AddSeconds(-15);
        }
        HideHoverPopup();
        _popupFailureLogged = false;
        _popupFailureUtc = default;
    }

    // Pure geometry: position next to vertical taskbars, above/below horizontal
    // taskbars, and clamp entirely to the active monitor's work area.
    internal static (int X, int Y) CalculateHoverPosition(
        int anchorLeft, int anchorTop, int anchorRight, int anchorBottom,
        int workLeft, int workTop, int workRight, int workBottom,
        int width, int height)
    {
        const int gap = 10, margin = 5;
        // The native virtual desktop may include monitors at negative
        // coordinates. Subtracting two signed Win32 coordinates and then
        // adding popup dimensions as int can wrap BEFORE the work-area clamp.
        // Use the same overflow-safe icon centre as MonitorFromPoint.
        var centre = HoverAnchorCenter(
            anchorLeft, anchorTop, anchorRight, anchorBottom);
        long x = (long)centre.X - width / 2;
        long y = (long)anchorTop - height - gap;
        if (anchorRight <= workLeft) // Left taskbar
        {
            x = (long)anchorRight + gap;
            y = (long)centre.Y - height / 2;
        }
        else if (anchorLeft >= workRight) // Right taskbar
        {
            x = (long)anchorLeft - width - gap;
            y = (long)centre.Y - height / 2;
        }
        else if (anchorBottom <= workTop) // Top taskbar
            y = (long)anchorBottom + gap;
        else if (y < (long)workTop + margin) // Overflow flyout near the top
            y = (long)anchorBottom + gap;

        // Do the clamp in widened arithmetic too. The final HWND position
        // remains representable even with invalid/extreme monitor metadata.
        long minX = Math.Clamp((long)workLeft + margin, int.MinValue, int.MaxValue);
        long minY = Math.Clamp((long)workTop + margin, int.MinValue, int.MaxValue);
        long maxX = Math.Clamp(
            Math.Max(minX, (long)workRight - width - margin), int.MinValue, int.MaxValue);
        long maxY = Math.Clamp(
            Math.Max(minY, (long)workBottom - height - margin), int.MinValue, int.MaxValue);
        return ((int)Math.Clamp(x, minX, maxX),
                (int)Math.Clamp(y, minY, maxY));
    }

    // Fit the existing proportional GDI card inside the actual monitor work
    // area. On a compact screen with 200–300% DPI, simply clamping x/y can
    // leave the right/bottom half clipped. The card renderer already scales
    // its fonts and cells from physical width; never introduce scrollbars.
    internal static (int Width, int Height) CalculateHoverSize(
        int dpi, int workWidth, int workHeight)
    {
        const int margin = 5;
        double dpiScale = Math.Clamp(dpi, 96, 288) / 96d;
        double availableWidth = Math.Max(1, workWidth - 2 * margin);
        double availableHeight = Math.Max(1, workHeight - 2 * margin);
        double scale = Math.Min(dpiScale,
            Math.Min(availableWidth / 480d, availableHeight / 220d));
        return (Math.Max(1, (int)Math.Floor(480d * scale)),
                 Math.Max(1, (int)Math.Floor(220d * scale)));
    }


}
