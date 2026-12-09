//! Scheduled-task reads, writes and the runtime task inventory.

use crate::tasks;

/// Registers or replaces a scheduled task from an XML definition, the equivalent
/// of `schtasks /Create /F /TN <name> /XML <file>`. The task name may carry a
/// folder path (`\ASUS\Agent`), which is resolved the same way the tool does.
/// Returns `0` on success, `87` for unusable arguments and the HRESULT otherwise.
///
/// # Safety
/// `name` and `xml` must be null-terminated UTF-16 strings readable for the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_register_task_from_xml(name: *const u16, xml: *const u16) -> i32 {
    tasks::register_from_xml(name, xml)
}

/// Removes a scheduled task, the equivalent of `schtasks /Delete /TN <name> /F`.
///
/// # Safety
/// `name` must be a null-terminated UTF-16 string readable for the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_delete_task(name: *const u16) -> i32 {
    tasks::delete(name)
}

/// Reads one scheduled task as `bit0` registered and `bit1` enabled, so a caller
/// can compare a requested state before writing and prove the write afterwards.
/// A name the scheduler never registered - or lives under a folder it does not
/// have - returns `0`, which is a verdict of absence. A negative return means no
/// verdict: the scheduler was unreachable, access was refused or the property
/// could not be read, and the caller must keep its own path.
///
/// # Safety
/// `name` must be a null-terminated UTF-16 string readable for the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_task_state(name: *const u16) -> i32 {
    tasks::state(name).unwrap_or(-1)
}

/// Enables or disables a scheduled task, the equivalent of
/// `schtasks /Change /TN <name> /Enable` or `/Disable`. `enabled` is a plain
/// flag - zero disables, anything else enables - so the bridge needs no
/// `VARIANT_BOOL` marshalling. Returns `0` when the task accepted the state,
/// `87` for unusable arguments and the HRESULT otherwise, including the
/// not-found code the scheduler answers for a name it never registered -
/// measured here as `0x80070002`, the same code removal treats as absence -
/// unlike removal, absence is not success here.
///
/// # Safety
/// `name` must be a null-terminated UTF-16 string readable for the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_set_task_enabled(name: *const u16, enabled: i32) -> i32 {
    tasks::set_enabled(name, enabled != 0)
}

/// Applies a batch of `Enabled` changes through one scheduler connection and
/// answers what the managed enable loop would have done with each item.
///
/// `list` holds `units` UTF-16 units forming `count` NUL-terminated `/TN`-style
/// paths and `wanted` `count` flags, nonzero enabling. `out` receives verdict
/// rows of 12 bytes - a `u32` input index, a `u32` verdict (`0` applied, `1`
/// already in the requested state and never written, `2` no such task, `3`
/// refused, `4` written but not confirmed, `5` cancelled here, `6` a change the
/// rollback could not re-open) and the `i32` scheduler HRESULT behind it - one
/// row per input item up to the point the batch stopped, then one row per
/// rollback refusal in the order the managed rollback loop would have reported
/// them. `cancel` is null or an `i32` the caller sets to stop the batch.
///
/// Returns the row count, `87` for unusable arguments and `-1` when the
/// scheduler was unreachable, so the caller runs its managed COM path and gets
/// the exception that path raises.
///
/// # Safety
/// `list` exposes `units` readable UTF-16 units, `wanted` `count` readable
/// flags, `cancel` is null or one readable `i32` and `out` is writable for
/// `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_set_task_enabled_checked(
    list: *const u16,
    units: i32,
    count: i32,
    wanted: *const i32,
    cancel: *const i32,
    out: *mut u8,
    capacity: usize,
) -> i32 {
    if units < 0 || count < 0 {
        return 87;
    }
    tasks::set_enabled_checked(
        list,
        units as usize,
        count as usize,
        wanted,
        cancel,
        out,
        capacity,
    )
}

/// Reads the runtime state of several scheduled tasks through one scheduler
/// connection. `list` holds `units` UTF-16 units forming `count` NUL-terminated
/// `/TN`-style names; `out` receives `count` rows of 24 bytes, each an `i32`
/// status (`0` answered, otherwise the scheduler HRESULT for that one task), a
/// `u32` with `bit0` enabled and `bit1` running, and the `NextRunTime` and
/// `LastRunTime` OLE `DATE` values exactly as the scheduler reports them. A task
/// that refused is a row, not a failed call, so one unreadable task never costs
/// the whole batch a second connection. Returns `0` when every row was written,
/// `87` for unusable arguments and `-1` when the scheduler was unreachable.
///
/// # Safety
/// `list` must expose `units` readable UTF-16 units and `out` must be writable
/// for `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_task_runtime_list(
    list: *const u16,
    units: i32,
    count: i32,
    out: *mut u8,
    capacity: i32,
) -> i32 {
    tasks::runtime_rows(list, units, count, out, capacity)
}

/// Reads one scheduled task definition without a `schtasks` process or a managed
/// COM binder. `name` is a NUL-terminated UTF-16 `/TN`-style path.
///
/// `*status` carries the verdict: `0` means `buffer` holds the XML, `1` means the
/// scheduler refused with the HRESULT still stored in `*status`, and `-1` means
/// this reader cannot answer, so the caller must keep its own behaviour rather
/// than treat an empty result as a missing task. A found definition is copied as
/// UTF-16 little-endian and NUL-terminated, and the return value is its byte
/// length excluding the terminator. When `buffer` is null or `capacity` is too
/// small for the definition plus terminator, `*status` stays `0` and the return
/// value is the negative required size, so the caller retries once with room.
///
/// # Safety
/// `name` must be a valid NUL-terminated UTF-16 string, `buffer` must be null or
/// point to at least `capacity` writable bytes, and `status` must point to a
/// writable `i32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_task_xml_utf16(
    name: *const u16,
    buffer: *mut u8,
    capacity: usize,
    status: *mut i32,
) -> isize {
    if status.is_null() {
        return -1;
    }
    *status = -1;
    let outcome = tasks::xml(name);
    let (bytes, code) = match &outcome {
        tasks::XmlOutcome::Found(bytes) => (bytes.as_slice(), 0),
        tasks::XmlOutcome::Hresult(code) => (&[][..], *code),
        tasks::XmlOutcome::NoVerdict => return -1,
    };
    *status = code;
    if code != 0 {
        return 0;
    }
    let required = bytes.len().saturating_add(2);
    if bytes.len() > isize::MAX as usize - 2 {
        *status = -1;
        return -1;
    }
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    *buffer.add(bytes.len() + 1) = 0;
    bytes.len() as isize
}

/// Reads a batch of task definitions over one Task Scheduler connection.
///
/// `list` holds `count` NUL-terminated UTF-16 `/TN` names packed into `units`
/// units; `out` receives `count` rows of `i32` status, `i32` payload length and
/// that many UTF-16 little-endian bytes. `0` means every row was written,
/// `-(needed)` asks the caller to retry with `needed` bytes, `87` rejects
/// unusable arguments and `-1` means no verdict, leaving the caller's own COM
/// reads in charge.
///
/// # Safety
/// `list` must expose `units` readable UTF-16 units and `out` must be writable
/// for `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_task_xml_batch_utf16(
    list: *const u16,
    units: i32,
    count: i32,
    out: *mut u8,
    capacity: i32,
) -> i32 {
    tasks::xml_batch(list, units, count, out, capacity)
}

/// Reads the whole local Task Scheduler tree as `path\tenabled\tstartup\tcommand`
/// rows in one pass.
///
/// `enrich` nonzero also fetches each task XML and reports whether the task has
/// a boot or logon trigger plus the raw (still HTML-encoded) `<Command>` body;
/// zero skips the XML entirely, which is what the periodic poll uses. The caller
/// decodes and environment-expands the command so entity handling stays in one
/// place. `cancel` is an optional pointer to an `i32` flag.
///
/// `-1` means no verdict, so the caller keeps its managed walk: a partial task
/// list must never be published as the complete set.
///
/// # Safety
/// `buffer` must be null or point to at least `capacity` writable bytes, and
/// `cancel` must be null or point to a readable `i32` for the call duration.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_task_inventory_utf8(
    enrich: i32,
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(rows) = tasks::read_inventory(enrich != 0, cancel) else {
        return -1;
    };
    let bytes = rows.as_bytes();
    let required = bytes.len().saturating_add(1);
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}
