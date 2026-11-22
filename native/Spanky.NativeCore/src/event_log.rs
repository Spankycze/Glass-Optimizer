//! One-pass enumeration of every registered event-log channel name.
//!
//! `wevtutil.exe el` answers this question by spawning a process, printing a
//! locale-formatted list and re-parsing it, which costs a child process plus a
//! text scan for a value a reader only ever needs as a set of names.
//! `EvtOpenChannelEnum` hands the same names back directly: one enumerator and
//! one `EvtNextChannelPath` call per channel, sorted alphabetically by the API.

use windows::Win32::Foundation::{
    ERROR_INSUFFICIENT_BUFFER, ERROR_MORE_DATA, ERROR_NO_MORE_ITEMS,
};
use windows::Win32::System::EventLog::{EvtClose, EvtNextChannelPath, EvtOpenChannelEnum};

/// Channel paths are up to 255 characters plus a terminator in practice, while
/// the API itself has no documented ceiling. Zeroing a maximal buffer for every
/// channel would cost more than the names it reads, so the walk starts small and
/// grows only when the API reports `ERROR_INSUFFICIENT_BUFFER`.
const NAME_UNITS: usize = 256;

/// Ceiling for the per-channel buffer; beyond it the name is unusual enough that
/// the walk reports no verdict instead of guessing.
const MAX_NAME_UNITS: usize = 8_192;

/// Channels registered on a real installation number in the hundreds. A partial
/// list would look like a complete one, so the walk refuses instead of stopping
/// at an arbitrary row count.
const MAX_CHANNELS: usize = 4_096;

/// Recovers the Win32 error code from an `Error`. Bindings report either the
/// raw code or the `0x8007` facility form of it, so both spellings are folded
/// onto one number before the loop decides what the failure means.
fn win32_code(error: &windows::core::Error) -> u32 {
    let raw = error.code().0 as u32;
    if raw & 0xFFFF_0000 == 0x8007_0000 {
        raw & 0x0000_FFFF
    } else {
        raw
    }
}

/// Builds the newline-separated UTF-8 list of channel paths. `None` is no
/// verdict — a refused enumerator, a failure that is not the documented end of
/// enumeration, a name the line format cannot carry or a list too large to
/// trust — and never an empty channel set.
pub unsafe fn enumerate_channel_paths() -> Option<String> {
    let Ok(enumerator) = EvtOpenChannelEnum(None, 0) else {
        return None;
    };

    let mut output = String::with_capacity(16 * 1024);
    let mut buffer = vec![0u16; NAME_UNITS];
    let mut channels = 0usize;
    let mut verdict = Some(());

    loop {
        // Reset every iteration: a failure may leave the previous count behind.
        let mut used = 0u32;
        match EvtNextChannelPath(enumerator, Some(&mut buffer), &mut used) {
            Ok(()) => {}
            Err(error) => {
                let code = win32_code(&error);
                if code == ERROR_NO_MORE_ITEMS.0 {
                    break;
                }
                if code == ERROR_INSUFFICIENT_BUFFER.0 || code == ERROR_MORE_DATA.0 {
                    let required = (used as usize).max(1);
                    let grown = required.saturating_add(16).max(buffer.len() * 2);
                    if grown > MAX_NAME_UNITS || grown <= buffer.len() {
                        verdict = None;
                        break;
                    }
                    buffer = vec![0u16; grown];
                    continue;
                }
                verdict = None;
                break;
            }
        }

        let Some(end) = buffer.iter().position(|&unit| unit == 0) else {
            verdict = None;
            break;
        };
        if end == 0 || end > 255 {
            verdict = None;
            break;
        }
        let name = String::from_utf16_lossy(&buffer[..end]);
        // A name carrying a tab or a line break cannot survive the one-cell
        // grammar, and the API never produces one; refusing is fail-closed.
        if name.contains(['\t', '\r', '\n', '\0']) {
            verdict = None;
            break;
        }
        channels += 1;
        if channels > MAX_CHANNELS {
            verdict = None;
            break;
        }
        output.push_str(&name);
        output.push('\n');
    }

    let _ = EvtClose(enumerator);
    verdict.map(|()| output)
}
