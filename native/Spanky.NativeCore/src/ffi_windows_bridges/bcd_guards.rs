//! BCD store reads and the elevated-tool guard verdicts.

use crate::bcd_store;
use crate::power_guard;
use crate::read_bounded_utf16_units;
use crate::verdict;
use crate::write_text_size_query;

/// Returns all installed scheme GUIDs and their friendly names as UTF-8 rows.
/// The `bcdedit /enum {current}` settings the application reads, as
/// `name\tvalue\n` rows, taken from the store hive instead of the tool.
///
/// Returns the number of bytes written including the terminating NUL; a null
/// `buffer` or `capacity == 0` asks for the required capacity, a capacity below
/// it is returned negated, and `-1` means no verdict: the hive could not be
/// opened, `{current}` could not be resolved to exactly one boot application, an
/// element enumeration stopped short, or a payload did not match the shape its
/// element id promises. A `0`-length answer is a verdict, not a failure - it
/// means the object carries none of the listed settings - which is why the
/// no-verdict sentinel stays `-1` and never the empty row set.
///
/// # Safety
/// `buffer`, when non-null, must be writable for `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_bcd_current_rows_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(text) = bcd_store::current_rows() else {
        return -1;
    };
    write_text_size_query(&text, buffer, capacity)
}

/// Reads a text a caller may hand as null without the rule changing meaning:
/// the managed gate treats a null status line as no success, so an empty unit
/// vector is the faithful reading. `None` appears only when no terminator
/// shows up inside the bound, which is a text this file must not answer for.
unsafe fn read_utf16_or_empty(value: *const u16) -> Option<Vec<u16>> {
    if value.is_null() {
        return Some(Vec::new());
    }
    read_bounded_utf16_units(value, 32_767)
}

/// Decides which registered Task Scheduler action belongs to this optimizer's
/// power plan guard, and hands back the GUID the guard uses as its own identity.
///
/// The names of the two guard tasks are shared with anything else on the machine
/// that registers a RuntimeHost task, so this answer is what allows or blocks
/// replacing and deleting them; a second engine deciding it would be a second
/// chance to remove a stranger's task.
///
/// `command` and `arguments` are the `<Exec>` values read from the registered
/// XML, `trusted_host` is the RuntimeHost path the caller intends to register and
/// `flag` the mode switch that identifies a guard run - the guard has lived both
/// as a `cmd.exe` task running a script and as this binary, and the parameter
/// order has stayed the same across that change.
///
/// `1` writes the canonical lowercase `D`-format GUID, thirty-six units plus a
/// terminator, and means the action is ours; `0` means it is not ours; `-1`
/// means no verdict - a host path or flag outside ASCII, or an unreadable text -
/// and the caller keeps its own rule.
///
/// # Safety
/// The four inputs must be null or point to readable, NUL-terminated UTF-16 of
/// at most 32767 units, and `out_guid` must be writable for `capacity` units.
#[no_mangle]
pub unsafe extern "C" fn spanky_guard_exec_owned_guid_utf16(
    command: *const u16,
    trusted_host: *const u16,
    arguments: *const u16,
    flag: *const u16,
    out_guid: *mut u16,
    capacity: u32,
) -> i32 {
    if out_guid.is_null() || capacity < 37 {
        return -1;
    }
    let (Some(command), Some(host), Some(arguments), Some(flag)) = (
        read_bounded_utf16_units(command, 32_767),
        read_bounded_utf16_units(trusted_host, 32_767),
        read_bounded_utf16_units(arguments, 32_767),
        read_bounded_utf16_units(flag, 32_767),
    ) else {
        return -1;
    };
    match power_guard::owned_exec_guid(&command, &host, &arguments, &flag) {
        None => -1,
        Some(None) => 0,
        Some(Some(guid)) => {
            std::ptr::copy_nonoverlapping(guid.as_ptr(), out_guid, guid.len());
            *out_guid.add(36) = 0;
            1
        }
    }
}

/// Decides whether a registered task is the guard shape that *earlier* releases
/// of this application created: `cmd.exe /D /S /C ""<our script>" <guid> …"`.
///
/// This is the migration gate. Without it every upgraded machine keeps a task the
/// current application cannot replace, because `/Create /F` and `/Delete` are both
/// destructive and both demand proof that the task is ours. The proof is as strict
/// as the host one, and it grants less: the right to replace or delete, never the
/// right to run, since the script was writable by anyone with local administrator
/// rights and the task runs as LocalSystem.
///
/// `command` and `arguments` are the `<Exec>` values read from the registered XML,
/// `trusted_cmd` is the system `cmd.exe` the caller treats as trusted and `script`
/// is the retired guard script path, unquoted.
///
/// `1` writes the canonical lowercase `D`-format GUID, thirty-six units plus a
/// terminator, and means the action is ours; `0` means it is not ours; `-1` means
/// no verdict - a trusted path or script outside ASCII, or an unreadable text - and
/// the caller keeps its own rule.
///
/// # Safety
/// The four inputs must be null or point to readable, NUL-terminated UTF-16 of at
/// most 32767 units, and `out_guid` must be writable for `capacity` units.
#[no_mangle]
pub unsafe extern "C" fn spanky_guard_legacy_cmd_owned_guid_utf16(
    command: *const u16,
    trusted_cmd: *const u16,
    arguments: *const u16,
    script: *const u16,
    out_guid: *mut u16,
    capacity: u32,
) -> i32 {
    if out_guid.is_null() || capacity < 37 {
        return -1;
    }
    let (Some(command), Some(cmd_path), Some(arguments), Some(script)) = (
        read_bounded_utf16_units(command, 32_767),
        read_bounded_utf16_units(trusted_cmd, 32_767),
        read_bounded_utf16_units(arguments, 32_767),
        read_bounded_utf16_units(script, 32_767),
    ) else {
        return -1;
    };
    match power_guard::legacy_cmd_owned_guid(&command, &cmd_path, &arguments, &script) {
        None => -1,
        Some(None) => 0,
        Some(Some(guid)) => {
            std::ptr::copy_nonoverlapping(guid.as_ptr(), out_guid, guid.len());
            *out_guid.add(36) = 0;
            1
        }
    }
}

/// Decides whether one line of the guard's own status log proves a completed
/// run. The guard appends forever, so a torn or hand-edited last record must
/// never read as a finished repair.
///
/// `1` for success, `0` for not success, `-1` for a text that could not be
/// read. No rule here leaves ASCII, so nothing else declines.
///
/// # Safety
/// `line` and `expected_guid` must be null or point to readable,
/// NUL-terminated UTF-16 of at most 32767 units.
#[no_mangle]
pub unsafe extern "C" fn spanky_guard_status_line_is_successful(
    line: *const u16,
    expected_guid: *const u16,
    complete: i32,
) -> i32 {
    let (Some(line), Some(expected)) = (
        read_utf16_or_empty(line),
        read_utf16_or_empty(expected_guid),
    ) else {
        return -1;
    };
    i32::from(power_guard::status_line_is_successful(
        &line,
        &expected,
        complete != 0,
    ))
}

/// Answers whether a BCD setting is still a line head in `bcdedit /enum
/// {current}` output, which is the read-back after asking the tool to delete
/// the value. Reporting a finished repair that left the platform clock
/// override in place is the failure this gate exists to prevent.
///
/// `1` present, `0` absent, `-1` no verdict: a name outside ASCII, an empty
/// name, or output longer than this reader takes.
///
/// # Safety
/// `output` and `name` must point to readable, NUL-terminated UTF-16, the
/// first of at most 32767 units and the second of at most 255.
#[no_mangle]
pub unsafe extern "C" fn spanky_bcd_setting_line_present(
    output: *const u16,
    name: *const u16,
) -> i32 {
    let (Some(text), Some(name)) = (
        read_bounded_utf16_units(output, 32_767),
        read_bounded_utf16_units(name, 255),
    ) else {
        return -1;
    };
    verdict(power_guard::setting_line_present(&text, &name))
}
