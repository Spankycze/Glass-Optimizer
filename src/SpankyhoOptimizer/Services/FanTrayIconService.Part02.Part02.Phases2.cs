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

    private void ShowContextMenuPhase(IntPtr menu)
    {
        try
        {
            FanProfile profile = FanProfileService.Load();
            bool fanHardwareAvailable = false;
            try { fanHardwareAvailable = LianLiSlInfinityService.Detect().Present; }
            catch (Exception ex) { LogService.Error("lianli", "Tray hardware detection failed", ex); }

            if (fanHardwareAvailable)
            {
                uint autoFlags = MfString | (profile.CpuTempTargetEnabled ? MfChecked : 0);
                AppendMenuW(menu, autoFlags, CmdAuto65, "AUTO 65 °C (min 1620 RPM)");
                AppendMenuW(menu, MfSeparator, 0, string.Empty);
                AppendMenuW(menu, MfString, Cmd700, "700 RPM");
                AppendMenuW(menu, MfString, Cmd1100, "1100 RPM");
                AppendMenuW(menu, MfString, Cmd1620, "1620 RPM");
                AppendMenuW(menu, MfString, Cmd2100, "2100 RPM");
                AppendMenuW(menu, MfSeparator, 0, string.Empty);
                AppendMenuW(menu, MfString, CmdOpen, "Otevřít Ventilátory");
            }
            else
            {
                AppendMenuW(menu, MfString | MfDisabled, 0,
                    "Ventilátory: Lian Li SL-Infinity nenalezeny");
            }
            AppendMenuW(menu, MfString, CmdRestart, "Restart Fan Agentu");

            bool cursorSucceeded = GetCursorPos(out Point point);
            TrayRect iconRect = default;
            bool shellSucceeded = false;
            if (!cursorSucceeded)
            {
                var iconId = new TrayNotifyIconIdentifier
                {
                    cbSize = (uint)Marshal.SizeOf<TrayNotifyIconIdentifier>(),
                    hWnd = _window,
                    uID = _id
                };
                shellSucceeded = Shell_NotifyIconGetRect(ref iconId, out iconRect) == 0;
            }
            var anchor = ResolveContextMenuAnchor(
                cursorSucceeded, point.X, point.Y, shellSucceeded,
                iconRect.left, iconRect.top, iconRect.right, iconRect.bottom);
            if (anchor is null) return;
            uint selected = TrackContextMenuWithWake(
                () => { _ = SetForegroundWindow(_window); },
                () => TrackPopupMenuEx(
                    menu,
                    TpmRightButton | TpmReturnCmd,
                    anchor.Value.X,
                    anchor.Value.Y,
                    _window,
                    IntPtr.Zero),
                message => { _ = PostMessageW(
                    _window, message, UIntPtr.Zero, IntPtr.Zero); });

            FanTrayAction action = selected switch
            {
                CmdAuto65 => FanTrayAction.ToggleAuto65,
                Cmd700 => FanTrayAction.Set700,
                Cmd1100 => FanTrayAction.Set1100,
                Cmd1620 => FanTrayAction.Set1620,
                Cmd2100 => FanTrayAction.Set2100,
                CmdOpen => FanTrayAction.OpenFans,
                CmdRestart => FanTrayAction.RestartAgent,
                _ => FanTrayAction.None
            };

            if (action != FanTrayAction.None)
                _actions.Enqueue(action);
        }
        finally
        {
            DestroyMenu(menu);
        }
    }
}
