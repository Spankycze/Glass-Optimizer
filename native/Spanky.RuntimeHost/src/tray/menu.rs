use std::io;
use std::ptr;

use crate::fan_profile::FanProfile;

use super::hover_layout::{has_usable_hover_anchor, hover_anchor_center};
use super::model::TrayCommand;
use super::win32::*;
use super::window::TrayCore;

const MF_STRING: u32 = 0x00000000;
const MF_DISABLED: u32 = 0x00000002;
const MF_CHECKED: u32 = 0x00000008;
const MF_SEPARATOR: u32 = 0x0800;
const TPM_RIGHTBUTTON: u32 = 0x0002;
const TPM_RETURNCMD: u32 = 0x0100;

const CMD_AUTO65: u32 = 1001;
const CMD_700: u32 = 1002;
const CMD_1100: u32 = 1003;
const CMD_1620: u32 = 1004;
const CMD_2100: u32 = 1005;
const CMD_OPEN_FANS: u32 = 1006;
const CMD_RESTART: u32 = 1007;

impl TrayCore {
    pub(super) fn show_context_menu(&mut self) -> io::Result<Option<TrayCommand>> {
        let menu = unsafe {
            // SAFETY: CreatePopupMenu vrací menu vlastněné tímto vláknem.
            CreatePopupMenu()
        };
        if menu == 0 {
            return Err(io::Error::last_os_error());
        }
        let menu = MenuGuard(menu);

        let profile = FanProfile::load(crate::paths::fan_profile_path()).unwrap_or_default();
        if self.latest.active {
            let flags = MF_STRING
                | if profile.cpu_temp_target_enabled {
                    MF_CHECKED
                } else {
                    0
                };
            append_menu_item(menu.0, flags, CMD_AUTO65, Some("AUTO 65 °C (min 1620 RPM)"))?;
            append_menu_item(menu.0, MF_SEPARATOR, 0, None)?;
            append_menu_item(menu.0, MF_STRING, CMD_700, Some("700 RPM"))?;
            append_menu_item(menu.0, MF_STRING, CMD_1100, Some("1100 RPM"))?;
            append_menu_item(menu.0, MF_STRING, CMD_1620, Some("1620 RPM"))?;
            append_menu_item(menu.0, MF_STRING, CMD_2100, Some("2100 RPM"))?;
            append_menu_item(menu.0, MF_SEPARATOR, 0, None)?;
            append_menu_item(
                menu.0,
                MF_STRING,
                CMD_OPEN_FANS,
                Some("Otevřít Ventilátory"),
            )?;
        } else {
            append_menu_item(
                menu.0,
                MF_STRING | MF_DISABLED,
                0,
                Some("Ventilátory: Lian Li SL-Infinity nenalezeny"),
            )?;
        }
        append_menu_item(menu.0, MF_STRING, CMD_RESTART, Some("Restart Fan Agentu"))?;

        let Some((x, y)) = self.context_menu_point() else {
            return Ok(None);
        };
        // SAFETY: SetForegroundWindow ovlivní pouze skryté okno tray.
        unsafe {
            let _ = SetForegroundWindow(self.hwnd);
        }
        let selected = unsafe {
            // SAFETY: Menu je platné a TrackPopupMenuEx běží na owner vlákně.
            TrackPopupMenuEx(
                menu.0,
                TPM_RIGHTBUTTON | TPM_RETURNCMD,
                x,
                y,
                self.hwnd,
                ptr::null(),
            )
        };
        // SAFETY: WM_NULL po tracku rozlušťní stale menu stav na platném HWND.
        unsafe {
            let _ = PostMessageW(self.hwnd, WM_NULL, 0, 0);
        }
        Ok(menu_command(selected))
    }

    fn context_menu_point(&self) -> Option<(i32, i32)> {
        let mut point = Point::default();
        let cursor_succeeded = unsafe {
            // SAFETY: point je platný výstupní parametr po celé volání.
            GetCursorPos(&mut point)
        };
        if cursor_succeeded != 0 {
            return Some((point.x, point.y));
        }

        let identifier = NotifyIconIdentifier {
            cb_size: std::mem::size_of::<NotifyIconIdentifier>() as u32,
            h_wnd: self.hwnd,
            u_id: TRAY_ICON_ID,
            ..Default::default()
        };
        let mut rectangle = Rect::default();
        let status = unsafe {
            // SAFETY: Obě struktury jsou platné výstupy Shell_NotifyIconGetRect.
            Shell_NotifyIconGetRect(&identifier, &mut rectangle)
        };
        if status == 0 && has_usable_hover_anchor(rectangle) {
            return Some(hover_anchor_center(rectangle));
        }
        None
    }
}

struct MenuGuard(isize);

impl Drop for MenuGuard {
    fn drop(&mut self) {
        if self.0 != 0 {
            // SAFETY: Guard výhradně vlastní menu z CreatePopupMenu.
            unsafe {
                let _ = DestroyMenu(self.0);
            }
        }
    }
}

fn append_menu_item(menu: isize, flags: u32, command: u32, text: Option<&str>) -> io::Result<()> {
    let text = text.map(wide);
    let text_pointer = text
        .as_deref()
        .map_or(ptr::null::<u16>(), |value| value.as_ptr());
    let appended = unsafe {
        // SAFETY: Menu je platné a text je nulou ukončený, případně NULL pro separator.
        AppendMenuW(menu, flags, command as usize, text_pointer)
    };
    if appended == 0 {
        Err(io::Error::last_os_error())
    } else {
        Ok(())
    }
}

fn menu_command(selected: u32) -> Option<TrayCommand> {
    match selected {
        CMD_AUTO65 => Some(TrayCommand::ToggleAuto65),
        CMD_700 => Some(TrayCommand::FixedRpm(700)),
        CMD_1100 => Some(TrayCommand::FixedRpm(1100)),
        CMD_1620 => Some(TrayCommand::FixedRpm(1620)),
        CMD_2100 => Some(TrayCommand::FixedRpm(2100)),
        CMD_OPEN_FANS => Some(TrayCommand::OpenFans),
        CMD_RESTART => Some(TrayCommand::RestartAgent),
        _ => None,
    }
}
