use crate::storage_volumes::is_rooted_path;
use crate::{
    appx_inventory, audio_endpoints, bcd_store, bounded_utf16_or_empty, cim_read, dir_walk,
    emit_cim_rows, event_log, grouping, power_guard, powershell_modules, read_bounded_utf16,
    read_bounded_utf16_units, reg_values, shell_handlers, shell_text, tasks, tray_icons, ver_info,
    verdict, write_text,
};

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
    let bytes = text.as_bytes();
    let required = bytes.len().saturating_add(1);
    if required > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity == 0 {
        return required as isize;
    }
    if capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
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


/// Reads every non-empty context-menu handler registration in one native pass.
///
/// Each UTF-8 row is `clsid\tpath\n`; `-` means the InprocServer32 value is absent.
/// `-1` means no complete verdict and another negative value is the required
/// buffer size including its terminator.
///
/// # Safety
/// `buffer` must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_shell_handler_rows_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    std::panic::catch_unwind(|| {
        // SAFETY: the caller satisfies the pointer and buffer contract above.
        let Some(text) = shell_handlers::read_rows() else {
            return -1;
        };
        unsafe { write_text(&text, buffer, capacity) }
    })
    .unwrap_or(-1)
}

/// Přečte inventuru context menu handlerů jedním native průchodem.
///
/// Každý UTF-8 řádek má tvar `name\tclsid\troot\tdisabled`; `-1` znamená
/// neúplný verdikt a jiná záporná hodnota vyžadovanou velikost bufferu včetně nuly.
///
/// # Safety
/// `buffer` musí být null pro dotaz na velikost nebo ukazovat na `capacity`
/// zapisovatelných bajtů po celou dobu volání.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_context_menu_handlers_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    std::panic::catch_unwind(|| {
        // SAFETY: volající splňuje výše uvedený kontrakt bufferu.
        let Some(text) = shell_handlers::read_context_menu_rows() else {
            return -1;
        };
        unsafe { write_text(&text, buffer, capacity) }
    })
    .unwrap_or(-1)
}

/// Přečte nejvyšší verze PowerShell modulů jedním native průchodem.
///
/// Názvy i kořeny jsou NUL ukončené UTF-16 pole. Každý UTF-8 řádek má tvar
/// `name\tversion`; chybějící modul má verzi `-`. `-1` znamená neúplný verdikt
/// a jiná záporná hodnota vyžadovanou velikost bufferu včetně nuly.
///
/// # Safety
/// `names` a `roots` musí ukazovat na uvedený počet UTF-16 jednotek;
/// `cancel` může být null nebo platný ukazatel na atomicky čtené `i32`.
/// `buffer` musí být null pro dotaz na velikost nebo ukazovat na `capacity`
/// zapisovatelných bajtů po celou dobu volání.
#[no_mangle]
pub unsafe extern "C" fn spanky_resolve_powershell_modules_utf8(
    names: *const u16,
    name_units: i32,
    name_count: i32,
    roots: *const u16,
    root_units: i32,
    root_count: i32,
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    std::panic::catch_unwind(|| {
        if names.is_null()
            || roots.is_null()
            || name_units < 0
            || root_units < 0
            || name_count < 0
            || root_count < 0
        {
            return -1;
        }
        // SAFETY: volající splňuje kontrakt délek a životnosti UTF-16 polí.
        let names = unsafe { std::slice::from_raw_parts(names, name_units as usize) };
        // SAFETY: stejný kontrakt platí pro pole kořenů.
        let roots = unsafe { std::slice::from_raw_parts(roots, root_units as usize) };
        let Some(text) = powershell_modules::resolve(
            names,
            name_count as usize,
            roots,
            root_count as usize,
            cancel,
        ) else {
            return -1;
        };
        // SAFETY: volající splňuje výše uvedený kontrakt bufferu.
        unsafe { write_text(&text, buffer, capacity) }
    })
    .unwrap_or(-1)
}



#[no_mangle]
/// Reads the `root\default` SystemRestore records as UTF-8 TSV rows
/// `DESCRIPTION\tCREATION_UNIX_MS\n`; `-1` is a row whose timestamp could not
/// be parsed. Pure read: no restore point is created, removed or modified.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
pub unsafe extern "C" fn spanky_get_system_restore_records_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    match cim_read::system_restore_records_tsv() {
        Some(output) => emit_cim_rows(output, buffer, capacity),
        None => -1,
    }
}

#[no_mangle]
/// Reads the install state of the fixed optional-feature list as UTF-8 TSV rows
/// `NAME\tINSTALL_STATE\n`, where `-1` is an unreadable property. Pure read.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
pub unsafe extern "C" fn spanky_get_optional_feature_states_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    match cim_read::optional_feature_states_tsv() {
        Some(output) => emit_cim_rows(output, buffer, capacity),
        None => -1,
    }
}



/// Memory Compression switch as reported by the PS_MMAgent provider:
/// `1` enabled, `0` disabled, `-1` the state could not be read.
#[no_mangle]
pub extern "C" fn spanky_get_memory_compression_state() -> i32 {
    match cim_read::memory_compression_state() {
        Some(true) => 1,
        Some(false) => 0,
        None => -1,
    }
}

/// Whether a CIM namespace answers a connect attempt: `1` available, `0` not
/// available, `-1` a namespace this build does not know. Only the namespaces
/// the Optimizer probes are accepted.
///
/// # Safety
/// `namespace` must be null or point to a UTF-16 string of at most 256 units.
#[no_mangle]
pub unsafe extern "C" fn spanky_is_cim_namespace_available(namespace: *const u16) -> i32 {
    let available = read_bounded_utf16(namespace, 256)
        .as_deref()
        .and_then(cim_read::namespace_available);
    match available {
        Some(true) => 1,
        Some(false) => 0,
        None => -1,
    }
}


/// Writes registered event-log channel paths as UTF-8, one path per line, in
/// the order `wevtutil.exe el` prints them.
///
/// A negative return value reports the required capacity; `-1` means no
/// verdict, so a caller must keep the result unknown rather than empty.
///
/// # Safety
/// When `buffer` is non-null and `capacity` is nonzero, it must point to at
/// least `capacity` writable bytes for the duration of this call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_event_log_channels_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(text) = event_log::enumerate_channel_paths() else {
        return -1;
    };
    let bytes = text.as_bytes();
    let required = bytes.len().saturating_add(1);
    if required > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity == 0 {
        return required as isize;
    }
    if capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

#[doc = "# Safety\n`buffer` must be null when `capacity` is zero, or writable for `capacity` bytes."]
#[no_mangle]
pub unsafe extern "C" fn spanky_get_windows_update_errors_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let result = std::panic::catch_unwind(|| unsafe {
        event_log::read_windows_update_errors()
            .map(|(count, message)| format!("{count}\n{message}"))
    });
    match result {
        Ok(Some(text)) => unsafe { write_text(&text, buffer, capacity) },
        _ => -1,
    }
}

/// Clears one event-log channel, which is the whole of what
/// `wevtutil.exe cl <channel>` does with no `/bu:` backup file.
///
/// Returns `0` when the log service cleared the channel, any other Win32 code
/// when it refused, and `-1` when the name cannot be a channel path, so the
/// caller keeps its own verdict instead of counting a refusal as cleared.
///
/// # Safety
/// `channel` must be a UTF-16 string of at most 32767 units or null.
#[no_mangle]
pub unsafe extern "C" fn spanky_clear_event_log(channel: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16(channel, 32_767) else {
        return event_log::NO_VERDICT;
    };
    event_log::clear_channel(&name)
}


#[no_mangle]
/// Groups an installed package by its package name, answering the ordinal of
/// the managed `DebloatCategory`: 0 Microsoft extras, 1 media, 2 gaming,
/// 3 communication, 4 tools, 5 third party.
///
/// `-1` means no verdict - a null, empty or over-long name - and the caller
/// keeps its own reading, which answers the same way for those names. `System`
/// is never answered here: that label is the protection verdict, and protection
/// is not a property of a name.
///
/// # Safety
/// `name` must be null or point to readable NUL-terminated UTF-16.
pub unsafe extern "C" fn spanky_classify_installed_app(name: *const u16) -> i32 {
    match read_bounded_utf16(name, 32_767) {
        Some(text) => grouping::package_category(&text),
        None => -1,
    }
}


/// Reads every value of one registry key as `name\tkind\tdata` rows.
///
/// `hive` selects `0` = HKLM, `1` = HKCU, `2` = HKU, `3` = HKCR; `view` selects
/// `0` = process default, `1` = 64-bit, `2` = 32-bit, which is how the managed
/// `RegistryHive`/`RegistryView` pairs are passed. `REG_EXPAND_SZ` data is
/// returned unexpanded, matching `RegistryValueOptions.DoNotExpandEnvironmentNames`
/// that every caller here uses.
///
/// `-1` means no verdict: a bad or empty path, an unopenable key, an enumeration
/// that stopped early or a limit that was hit. An existing key with no values
/// returns an empty row set, which is a real answer and not a fallback.
///
/// # Safety
/// `subkey` must be a valid NUL-terminated UTF-16 string. When `buffer` is
/// non-null and `capacity` is nonzero, it must point to at least `capacity`
/// writable bytes for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_registry_key_values_utf8(
    hive: i32,
    view: u32,
    subkey: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use windows::Win32::System::Registry::{
        HKEY_CLASSES_ROOT, HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE, HKEY_USERS,
    };

    if subkey.is_null() {
        return -1;
    }
    // A registry path has no wildcard semantics, so only characters that would
    // break the row grammar or the API itself are refused. Control characters
    // are illegal in key names; a value name is escaped separately.
    let mut units: Vec<u16> = Vec::with_capacity(128);
    let mut index = 0usize;
    loop {
        let unit = *subkey.add(index);
        if unit == 0 {
            break;
        }
        if index >= 32_767 || unit < 0x20 || unit == 0x7f {
            return -1;
        }
        units.push(unit);
        index += 1;
    }
    if units.is_empty() || units.iter().all(|unit| *unit == 0x2E) {
        return -1;
    }
    let base = match hive {
        0 => HKEY_LOCAL_MACHINE,
        1 => HKEY_CURRENT_USER,
        2 => HKEY_USERS,
        3 => HKEY_CLASSES_ROOT,
        _ => return -1,
    };
    let Some(rows) = reg_values::read_key_rows(base, view, &String::from_utf16_lossy(&units))
    else {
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

/// Reads the current user's AppX inventory as eight escaped TSV columns.
///
/// `-1` means no verdict, including cancellation or an incomplete enumeration;
/// the caller must keep its managed reader rather than publish a partial list.
///
/// # Safety
/// `cancel` must be null or point to a readable `i32`, and `buffer` must be null
/// for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_installed_app_rows_utf8(
    include_details: i32,
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(rows) = appx_inventory::read_rows(include_details != 0, cancel) else {
        return -1;
    };
    emit_cim_rows(rows, buffer, capacity)
}

/// Finds one exact package identity for the current user or all users.
///
/// A lone dash is a confirmed absence. `-1` is no verdict and keeps the caller's
/// managed lookup in charge, which is required before a privileged mutation.
///
/// # Safety
/// `full_name` must point to readable NUL-terminated UTF-16, and `buffer` must
/// be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_find_installed_package_utf8(
    full_name: *const u16,
    all_users: i32,
    include_details: i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(full_name) = read_bounded_utf16(full_name, 32_767) else {
        return -1;
    };
    let Some(row) = appx_inventory::find_package(&full_name, all_users != 0, include_details != 0)
    else {
        return -1;
    };
    emit_cim_rows(row, buffer, capacity)
}

/// Resolves a package logo path, including absolute package paths and scale variants.
///
/// # Safety
/// `root` must point to a readable non-empty NUL-terminated UTF-16 string.
/// `relative` may point to an empty NUL-terminated UTF-16 string, and `buffer`
/// must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_resolve_installed_app_logo_utf8(
    root: *const u16,
    relative: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let (Some(root), Some(relative)) = (
        read_bounded_utf16(root, 32_767),
        bounded_utf16_or_empty(relative, 32_767),
    ) else {
        return -1;
    };
    emit_cim_rows(appx_inventory::logo_row(&root, &relative), buffer, capacity)
}

#[no_mangle]
/// Reads one registry value through a single key open and one query.
///
/// The row is a `kind` and a data cell separated by a tab, encoded exactly the
/// way `spanky_read_registry_key_values_utf8` encodes the third column of its
/// rows, so one decoder serves both exports. A row that is a single dash means
/// the key opened and the value is genuinely absent, which a caller may act on.
/// `-1` means no verdict at all: a refused or missing key, a type whose stored
/// length contradicts it, or an argument that cannot name a registry path, and
/// the caller keeps its own reader. A null or too-small buffer answers with the
/// exact negative capacity, as the sibling exports do.
///
/// `hive` is 0 HKLM, 1 HKCU, 2 HKU, 3 HKCR. `view` is 0 default, 1 64-bit,
/// 2 32-bit. An empty `name` selects the default value of the key.
///
/// # Safety
/// `subkey` and `name` must point to readable NUL-terminated UTF-16 strings, and
/// `buffer` must be null for a size query or point to `capacity` writable bytes
/// for the duration of the call.
pub unsafe extern "C" fn spanky_read_registry_value_utf8(
    hive: i32,
    view: u32,
    subkey: *const u16,
    name: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use windows::Win32::System::Registry::{
        HKEY_CLASSES_ROOT, HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE, HKEY_USERS,
    };

    let base = match hive {
        0 => HKEY_LOCAL_MACHINE,
        1 => HKEY_CURRENT_USER,
        2 => HKEY_USERS,
        3 => HKEY_CLASSES_ROOT,
        _ => return -1,
    };
    // Registry paths and value names carry no wildcard semantics, so only the
    // characters the API itself refuses, or that would break the row grammar,
    // are rejected up front rather than reported as an absent value.
    let read_wide = |value: *const u16, limit: usize, is_name: bool| -> Option<String> {
        if value.is_null() {
            return None;
        }
        let mut units: Vec<u16> = Vec::with_capacity(64);
        let mut index = 0usize;
        loop {
            let unit = *value.add(index);
            if unit == 0 {
                break;
            }
            if index >= limit || unit < 0x20 || unit == 0x7f {
                return None;
            }
            units.push(unit);
            index += 1;
        }
        if units.is_empty() {
            return is_name.then(String::new);
        }
        if !is_name && units.iter().all(|unit| *unit == 0x2e) {
            return None;
        }
        Some(String::from_utf16_lossy(&units))
    };
    let path = match read_wide(subkey, 32_767, false) {
        Some(text) => text,
        None => return -1,
    };
    let value_name = match read_wide(name, 16_383, true) {
        Some(text) => text,
        None => return -1,
    };
    let row = match reg_values::read_value_row(base, view, &path, &value_name) {
        Some(text) => text,
        None => return -1,
    };
    let bytes = row.as_bytes();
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

/// Reads selected registry values through one key open.
///
/// `names` is a newline-delimited list of non-empty value names. The payload
/// starts with `present\t<count>` or `absent\t<count>`; a present key then carries
/// one `kind\tdata` row per name in request order, and `-` proves a missing value.
/// A missing key is a confirmed absence; `-1` is no verdict and keeps the caller's
/// managed reader in charge. A null or too-small buffer returns the exact negative
/// capacity, including the terminating NUL.
///
/// # Safety
/// `subkey` and `names` must point to readable NUL-terminated UTF-16 strings, and
/// `buffer` must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_registry_values_utf8(
    hive: i32,
    view: u32,
    subkey: *const u16,
    names: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use windows::Win32::System::Registry::{
        HKEY_CLASSES_ROOT, HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE, HKEY_USERS,
    };

    let base = match hive {
        0 => HKEY_LOCAL_MACHINE,
        1 => HKEY_CURRENT_USER,
        2 => HKEY_USERS,
        3 => HKEY_CLASSES_ROOT,
        _ => return -1,
    };
    let Some(path) = read_bounded_utf16(subkey, 32_767) else {
        return -1;
    };
    if path.is_empty()
        || path.chars().any(|ch| ch < ' ' || ch == '\u{7f}')
        || path.chars().all(|ch| ch == '.')
    {
        return -1;
    }
    let Some(list) = read_bounded_utf16(names, 32_767) else {
        return -1;
    };
    let names: Vec<String> = list.split('\n').map(str::to_owned).collect();
    if names.len() > 64
        || names.iter().any(|name| {
            name.is_empty()
                || name.len() > 16_383
                || name.chars().any(|ch| ch < ' ' || ch == '\u{7f}')
        })
    {
        return -1;
    }
    let Some(rows) = reg_values::read_value_rows(base, view, &path, &names) else {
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

/// Answers whether every registered current-user tray icon has `IsPromoted = 1`.
///
/// Returns `1` for all promoted, `0` for a missing root, an unopenable icon key
/// or an unpromoted icon, and `-1` when cancellation, an unexpected registry
/// value or an incomplete enumeration leaves the caller without a safe verdict.
///
/// # Safety
/// `cancel` must be null or point to a readable `i32` for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_tray_icons_all_promoted(cancel: *const i32) -> i32 {
    match tray_icons::all_promoted(cancel) {
        Some(true) => 1,
        Some(false) => 0,
        None => -1,
    }
}

/// Přečte existující audio endpointy FxProperties jako TSV s označením rootu;
/// `-1` znamená, že není spolehlivý verdikt.
///
/// # Safety
/// `cancel` musí být null nebo ukazovat na čitelné `i32`; `buffer` musí být null
/// pro dotaz na velikost nebo ukazovat na `capacity` zapisovatelných bajtů po celou dobu volání.
#[no_mangle]
pub unsafe extern "C" fn spanky_audio_endpoint_ids_utf8(
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(rows) = audio_endpoints::endpoint_ids(cancel) else {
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

/// Expands one shell indirect string (`@{…?ms-resource://…}`, `@%SystemRoot%…`)
/// into the text the shell would display, as NUL-terminated UTF-8.
///
/// The deployment service caches a package display name in the registry: store
/// apps get the literal text there, system apps get the indirect grammar which
/// only the shell can resolve. This answers the second form without marshalling
/// a package object and walking its resource map.
///
/// `-1` means no verdict and the caller keeps its own reading: the string is not
/// in the indirect grammar, the shell refused it, the resolved text would have
/// been truncated, or the arguments cannot name a string. A null or too-small
/// buffer answers with the exact negative capacity, as the sibling exports do.
///
/// # Safety
/// `source` must point to readable NUL-terminated UTF-16 and `buffer` must be
/// null for a size query or point to `capacity` writable bytes for the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_resolve_indirect_string_utf8(
    source: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(text) = read_bounded_utf16(source, 32_767) else {
        return -1;
    };
    let Some(resolved) = shell_text::resolve(&text) else {
        return -1;
    };
    let bytes = resolved.as_bytes();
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

/// Reads `CompanyName`, `ProductVersion` and `FileVersion` of one executable as
/// a single tab-separated UTF-8 row.
///
/// `-1` means the file could not be reached, so the caller keeps its own
/// missing-file behaviour. A file that exists without a usable version resource
/// returns three `-` cells, which every caller already maps to "unknown".
///
/// # Safety
/// `path` must be a valid NUL-terminated UTF-16 string. When `buffer` is
/// non-null and `capacity` is nonzero, it must point to at least `capacity`
/// writable bytes for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_version_info_utf8(
    path: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    if path.is_null() {
        return -1;
    }
    // Tabs are legal in file names, so they survive here and are escaped in the
    // output; every other control character cannot reach an API path anyway.
    let mut units: Vec<u16> = Vec::with_capacity(128);
    let mut index = 0usize;
    loop {
        let unit = *path.add(index);
        if unit == 0 {
            break;
        }
        if index >= 32_767 || (unit < 0x20 && unit != 0x09) || unit == 0x7f {
            return -1;
        }
        units.push(unit);
        index += 1;
    }
    let mut text = String::from_utf16_lossy(&units);
    if text.is_empty() {
        return -1;
    }
    text = text.replace('/', &dir_walk::SEPARATOR.to_string());
    while text.ends_with(dir_walk::SEPARATOR) && text.len() > 3 {
        text.pop();
    }
    if !is_rooted_path(&text) {
        return -1;
    }
    // The extended prefix only helps paths that are already normalised: it
    // disables parsing, so a relative segment would be looked up literally and
    // answer a different file than the managed reader would.
    if text.len() > 259
        && !text.starts_with(dir_walk::EXTENDED_PREFIX)
        && !text.split(dir_walk::SEPARATOR).any(|part| part == "..")
    {
        text = format!("{}{}", dir_walk::EXTENDED_PREFIX, text);
    }

    let (company, product, file) = match ver_info::read(&text) {
        ver_info::VersionInfo::Unreachable => return -1,
        ver_info::VersionInfo::Silent => (None, None, None),
        ver_info::VersionInfo::Present {
            company,
            product_version,
            file_version,
        } => (company, product_version, file_version),
    };

    use std::fmt::Write;
    let mut row = String::with_capacity(128);
    let _ = writeln!(
        row,
        "{}\t{}\t{}",
        reg_values::cell(company),
        reg_values::cell(product),
        reg_values::cell(file)
    );
    let bytes = row.as_bytes();
    let required = bytes.len().saturating_add(1);
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}
