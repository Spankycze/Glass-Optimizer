//! Shell handlers, context menu, PowerShell modules, restore points, optional features, CIM and the event log.

use crate::cim_read;
use crate::emit_cim_rows;
use crate::event_log;
use crate::powershell_modules;
use crate::read_bounded_utf16;
use crate::shell_handlers;
use crate::write_text;
use crate::write_text_size_query;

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
    write_text_size_query(&text, buffer, capacity)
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
