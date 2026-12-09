use super::text::*;
use super::*;

pub(crate) struct MenuGuard(pub(crate) isize);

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

pub(crate) fn append_menu_item(
    menu: isize,
    flags: u32,
    command: u32,
    text: Option<&str>,
) -> io::Result<()> {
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

pub(crate) fn menu_command(selected: u32) -> Option<TrayCommand> {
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

pub(crate) fn should_queue_open_click(
    last_click: Option<u64>,
    now: u64,
    double_click_ms: u32,
) -> bool {
    let interval = if (1..=5000).contains(&double_click_ms) {
        u64::from(double_click_ms)
    } else {
        500
    };
    last_click.is_none_or(|last| now.wrapping_sub(last) >= interval)
}
