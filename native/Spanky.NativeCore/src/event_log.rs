//! One-pass enumeration of every registered event-log channel name, and the
//! per-channel clear the maintenance action asks for.
//!
//! `wevtutil.exe el` answers the first question by spawning a process, printing
//! a locale-formatted list and re-parsing it, which costs a child process plus a
//! text scan for a value a reader only ever needs as a set of names.
//! `EvtOpenChannelEnum` hands the same names back directly: one enumerator and
//! one `EvtNextChannelPath` call per channel, sorted alphabetically by the API.

use windows::core::PCWSTR;
use windows::Win32::Foundation::{ERROR_INSUFFICIENT_BUFFER, ERROR_MORE_DATA, ERROR_NO_MORE_ITEMS};
use windows::Win32::System::EventLog::{
    EvtClearLog, EvtClose, EvtFormatMessage, EvtFormatMessageEvent, EvtNext, EvtNextChannelPath,
    EvtOpenChannelEnum, EvtOpenPublisherMetadata, EvtQuery, EvtQueryChannelPath,
    EvtQueryReverseDirection, EVT_HANDLE,
};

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
pub(crate) fn win32_code(error: &windows::core::Error) -> u32 {
    let raw = error.code().0 as u32;
    if raw & 0xFFFF_0000 == 0x8007_0000 {
        raw & 0x0000_FFFF
    } else {
        raw
    }
}

/// The enumerator above refuses a name longer than 255 units, so a clear
/// request carrying more is not a channel path this process was ever handed.
const MAX_CHANNEL_UNITS: usize = 255;

/// Answers `EvtClearLog` did not run, so the caller keeps its own verdict
/// instead of reading a refusal as a cleared channel.
pub const NO_VERDICT: i32 = -1;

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
                    let Some(grown) = grown_name_units(used, buffer.len()) else {
                        verdict = None;
                        break;
                    };
                    buffer = vec![0u16; grown];
                    continue;
                }
                verdict = None;
                break;
            }
        }

        let Some(name) = channel_name(&buffer) else {
            verdict = None;
            break;
        };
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

/// The next buffer size when the API asked for a larger one, or `None` when the
/// request cannot be honoured without guessing.
fn grown_name_units(required: u32, current: usize) -> Option<usize> {
    let wanted = (required as usize).max(1);
    let grown = wanted.saturating_add(16).max(current * 2);
    if grown > MAX_NAME_UNITS || grown <= current {
        return None;
    }
    Some(grown)
}

/// The channel name the API just wrote, or `None` when the buffer does not hold
/// a name this walk may report: no terminator, an impossible length, or a
/// character the one-cell row grammar cannot carry.
fn channel_name(buffer: &[u16]) -> Option<String> {
    let end = buffer.iter().position(|&unit| unit == 0)?;
    if end == 0 || end > MAX_CHANNEL_UNITS {
        return None;
    }
    let name = String::from_utf16_lossy(&buffer[..end]);
    if name.contains(['\t', '\r', '\n', '\0']) {
        return None;
    }
    Some(name)
}

/// `wevtutil.exe cl <channel>` without `/bu:` is one `EvtClearLog` call with no
/// session and no target file, so this asks the log service for the same thing
/// and reports its verdict as a number instead of an exit code to parse.
///
/// `0` means the channel was cleared. Any other value is the Win32 code the
/// service answered with, and `-1` means this function refused to answer at all
/// because the name cannot be a channel path; the caller keeps its own verdict
/// for that case instead of reading a refusal as an empty log.
pub fn clear_channel(channel: &str) -> i32 {
    if channel.is_empty() || channel.contains('\0') {
        return NO_VERDICT;
    }
    let mut wide: Vec<u16> = channel.encode_utf16().collect();
    // The enumerator above refuses a name longer than 255 units, so a longer
    // string is not a channel path this process was ever handed.
    if wide.len() > MAX_CHANNEL_UNITS {
        return NO_VERDICT;
    }
    wide.push(0);
    match unsafe { EvtClearLog(None, PCWSTR(wide.as_ptr()), PCWSTR::null(), 0) } {
        Ok(()) => 0,
        Err(error) => {
            let code = win32_code(&error);
            // A refusal is always reported as a nonzero answer; a code too
            // large for a positive `i32` still must not read as the `-1`
            // no-verdict marker that sends the caller back to the tool.
            if code > i32::MAX as u32 {
                i32::MAX
            } else {
                code as i32
            }
        }
    }
}

const UPDATE_CHANNEL: &str = "Microsoft-Windows-WindowsUpdateClient/Operational";
const UPDATE_QUERY: &str = "*[System[(Level=2)]]";
const UPDATE_PUBLISHER: &str = "Microsoft-Windows-WindowsUpdateClient";
const UPDATE_EVENT_LIMIT: u32 = 80;
const UPDATE_MESSAGE_UNITS: u32 = 65_536;

fn terminated_wide(text: &str) -> Vec<u16> {
    let mut wide: Vec<u16> = text.encode_utf16().collect();
    wide.push(0);
    wide
}

unsafe fn format_update_message(metadata: EVT_HANDLE, event: EVT_HANDLE) -> Option<String> {
    let mut used = 0u32;
    let flags = EvtFormatMessageEvent.0;
    let first =
        unsafe { EvtFormatMessage(Some(metadata), Some(event), 0, None, flags, None, &mut used) };
    if let Err(error) = first {
        if win32_code(&error) != ERROR_INSUFFICIENT_BUFFER.0 {
            return None;
        }
    }
    if used == 0 || used > UPDATE_MESSAGE_UNITS {
        return None;
    }
    let mut buffer = vec![0u16; used as usize];
    unsafe {
        EvtFormatMessage(
            Some(metadata),
            Some(event),
            0,
            None,
            flags,
            Some(buffer.as_mut_slice()),
            &mut used,
        )
    }
    .ok()?;
    if used == 0 || used as usize > buffer.len() {
        return None;
    }
    let end = buffer.iter().position(|&unit| unit == 0)?;
    Some(String::from_utf16_lossy(&buffer[..end]))
}

pub unsafe fn read_windows_update_errors() -> Option<(u32, String)> {
    let channel = terminated_wide(UPDATE_CHANNEL);
    let query = terminated_wide(UPDATE_QUERY);
    let publisher = terminated_wide(UPDATE_PUBLISHER);
    let Ok(result_set) = (unsafe {
        EvtQuery(
            None,
            PCWSTR(channel.as_ptr()),
            PCWSTR(query.as_ptr()),
            EvtQueryChannelPath.0 | EvtQueryReverseDirection.0,
        )
    }) else {
        return None;
    };
    let metadata =
        unsafe { EvtOpenPublisherMetadata(None, PCWSTR(publisher.as_ptr()), PCWSTR::null(), 0, 0) };
    let Ok(metadata) = metadata else {
        let _ = unsafe { EvtClose(result_set) };
        return None;
    };

    let mut count = 0u32;
    let mut last_error = String::new();
    let mut complete = true;
    loop {
        let mut event = EVT_HANDLE::default();
        let mut returned = 0u32;
        match unsafe {
            EvtNext(
                result_set,
                std::slice::from_mut(&mut event.0),
                0,
                0,
                &mut returned,
            )
        } {
            Ok(()) if returned == 1 && !event.is_invalid() => {}
            Err(error) if win32_code(&error) == ERROR_NO_MORE_ITEMS.0 => break,
            _ => {
                complete = false;
                break;
            }
        }
        count += 1;
        if last_error.is_empty() {
            let message = unsafe { format_update_message(metadata, event) };
            let _ = unsafe { EvtClose(event) };
            let Some(message) = message else {
                complete = false;
                break;
            };
            last_error = message;
        } else {
            let _ = unsafe { EvtClose(event) };
        }
        if count == UPDATE_EVENT_LIMIT {
            break;
        }
    }
    let _ = unsafe { EvtClose(metadata) };
    let _ = unsafe { EvtClose(result_set) };
    // A truncated enumeration is not a count. Reporting the events read before
    // the failure would answer "how many errors" with a smaller number, exactly
    // like the managed reader that reports an unknown state when it throws.
    if !complete {
        None
    } else {
        Some((count, last_error))
    }
}

#[cfg(test)]
mod tests;
