use super::*;

/// Reads what one text rule captured out of tool or application output, as
/// NUL-terminated UTF-8: the digit `fsutil` wrote, or the three fields of a
/// `powercfg` argument the app itself wrote, tab-separated on one row.
///
/// An empty answer is the verdict "this text holds no such capture", which is
/// what the managed match returns as no match at all. `-1` means no verdict and
/// the caller keeps its own rule: a missing or oversized text, an unknown `rule`
/// number, or a text whose character classes the two engines could answer
/// differently.
///
/// The rule numbers are the managed facade's `ToolTextCapture` constants:
/// `1` is `\bNTFS\s+DisableDeleteNotify\s*=\s*([01])\b` and `2` is
/// `DisableLastAccess\s*=\s*(\d+)`. What comes back is the captured text, never
/// a parsed number - `int.TryParse` stays with the caller, so an oversized run
/// stays as unknown there as it is here.
///
/// # Safety
/// `text` must point to readable NUL-terminated UTF-16, and `buffer` must be
/// null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_tool_text_capture_utf8(
    text: *const u16,
    rule: u32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(units) = read_bounded_utf16_units(text, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let answer = match rule {
        tool_output::CAPTURE_TRIM_NOTIFY => tool_output::ntfs_trim_notify(&units),
        tool_output::CAPTURE_LAST_ACCESS => {
            tool_output::label_digits(&units, "disablelastaccess", tool_output::EQUALS)
        }
        _ => return -1,
    };
    match answer {
        Some(capture) => write_text(&capture, buffer, capacity),
        None => -1,
    }
}

/// Reads the subgroup, setting and value of a `/setacvalueindex` argument the
/// app wrote for `powercfg`, as one tab-separated UTF-8 row.
///
/// An empty answer is the verdict "this is not such an argument", which is what
/// the managed match answers for anything else; `-1` means no verdict and the
/// caller keeps its own rule.
///
/// # Safety
/// `args` must point to readable NUL-terminated UTF-16, and `buffer` must be
/// null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_set_ac_value_args_utf8(
    args: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(units) = read_bounded_utf16_units(args, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    match tool_output::set_ac_value_args(&units) {
        Some(row) => write_text(&row, buffer, capacity),
        None => -1,
    }
}

/// Answers the privileged launch contract for an executable path: `1` for a
/// name on the approved list, `0` for one that is certainly not, `-1` where the
/// managed list has to decide because the name is not pure ASCII.
///
/// # Safety
/// `file` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_privileged_executable_allowed(file: *const u16) -> i32 {
    let Some(units) = read_bounded_utf16_units(file, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(privileged_gate::executable_allowed(&units))
}

/// Answers the privileged launch contract for one executable's arguments: `1`
/// for arguments inside the approved shape, `0` for ones outside it, `-1` for
/// no verdict, which the caller must treat as its own refusal rule.
///
/// # Safety
/// `executable` and `arguments` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_privileged_arguments_allowed(
    executable: *const u16,
    arguments: *const u16,
) -> i32 {
    let Some(executable) = read_bounded_utf16_units(executable, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(arguments) = read_bounded_utf16_units(arguments, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(privileged_gate::arguments_allowed(&executable, &arguments))
}

/// Answers `WindowsDefaultGuardService.IsExpectedKind`: the registry value kind
/// a guarded name is understood as, or `-1` for a name outside the table.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_default_guard_expected_kind(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    default_guard::expected_kind(&name).unwrap_or(-1)
}

/// Answers `RestoresByRemovingValue`: `1` when the restore deletes the value so
/// Windows restores its own default, `0` when it writes a number back.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_default_guard_restores_by_removing(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(default_guard::restores_by_removing(&name))
}

/// Answers `NeedsAdministrator` for a guard group identifier.
///
/// # Safety
/// `group` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_default_guard_needs_administrator(group: *const u16) -> i32 {
    let Some(group) = read_bounded_utf16_units(group, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(default_guard::needs_administrator(&group))
}

/// Answers `ShouldRestore`. `kind` is the registry value kind, or `-1` when the
/// caller has no kind; `value` is the invariant-culture text of the observed
/// value, and a null pointer is an absent value rather than an unreadable one.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16, and `value` must be
/// null or point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_default_guard_should_restore(
    name: *const u16,
    kind: i32,
    value: *const u16,
) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let text = if value.is_null() {
        None
    } else {
        match read_bounded_utf16_units(value, TOOL_OUTPUT_LIMIT) {
            Some(units) => Some(units),
            None => return -1,
        }
    };
    verdict(default_guard::should_restore(&name, kind, text.as_deref()))
}

/// Answers whether a worker action may only run in an elevated worker process:
/// `1` for a privileged action, `0` for a name the list certainly does not
/// carry, `-1` for a name that is not pure ASCII, where the managed list keeps
/// deciding as it did before the lists moved.
///
/// # Safety
/// `action` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_worker_action_requires_elevation(action: *const u16) -> i32 {
    let Some(action) = read_bounded_utf16_units(action, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(worker_actions::requires_elevation(&action))
}

/// Answers whether the worker host dispatches `action` at all: `1` for a
/// handled action, `0` for one it certainly does not dispatch, `-1` for a name
/// that is not pure ASCII, which the managed list decides as it did before.
///
/// # Safety
/// `action` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_worker_action_is_handled(action: *const u16) -> i32 {
    let Some(action) = read_bounded_utf16_units(action, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(worker_actions::is_handled(&action))
}

/// Answers whether the AI resource manager must keep its hands off a service
/// identity: `1` for critical, `0` for a name that is not, `-1` for a name
/// outside the ASCII branch the managed rule takes for it.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_service_is_critical(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(critical_service::service_is_critical(&name))
}

/// Validates an extracted archive tree without following reparse points.
///
/// # Safety
/// `root` must point to a readable NUL-terminated UTF-16 path.
#[no_mangle]
pub unsafe extern "C" fn spanky_validate_extracted_archive_tree(root: *const u16) -> i32 {
    let Some(path) = rooted_extended_path(root) else {
        return -1;
    };
    match std::panic::catch_unwind(|| archive_tree::validate(&path)) {
        Ok(Some(verdict)) => verdict,
        _ => -1,
    }
}

/// Answers whether every segment of an already normalised archive member is a
/// path Windows may extract under the destination: `1` for safe, `0` for the
/// rejection the managed rule throws for, `-1` for text the core does not
/// judge, which includes a name outside ASCII and the three reserved superscript
/// digits. The managed rule names the offending segment in its exception, so it
/// still walks the segments to build that message; this answer is what lets a
/// member through without the walk.
///
/// # Safety
/// `entry` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_archive_entry_parts_are_safe(entry: *const u16) -> i32 {
    let Some(entry) = read_bounded_utf16_units(entry, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(entry_guard::archive_entry_parts_are_safe(&entry))
}

/// Answers whether every line of a `tar -tvf` listing names an ordinary file or
/// a directory: `1` when it does, `0` for a link, device, FIFO or an unlisted
/// type, and `-1` only for a listing the reader could not take in whole. An
/// empty listing is vacuously plain; the managed rule throws for it before it
/// asks.
///
/// # Safety
/// `listing` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_archive_listing_types_are_plain(listing: *const u16) -> i32 {
    let Some(listing) = read_bounded_utf16_units(listing, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(Some(entry_guard::archive_listing_types_are_plain(&listing)))
}

/// Answers whether `name` is a Windows service identity the start-type
/// transaction may write a receipt for: `1` for an allowed name of at most
/// eighty units, `0` for anything the managed validator rejects, `-1` only for
/// text that could not be read.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_service_start_name_is_valid(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(Some(name_rules::service_start_name_is_valid(&name)))
}

/// Answers whether `path` is a scheduled task folder the scheduler may be
/// pointed at: `1` for an absolute folder with no doubled separator and no
/// `.` or `..` segment, `0` for anything the managed validator rejects, `-1`
/// only for text that could not be read.
///
/// # Safety
/// `path` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_task_path_is_valid(path: *const u16) -> i32 {
    let Some(path) = read_bounded_utf16_units(path, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(Some(name_rules::task_path_is_valid(&path)))
}

/// Answers whether `url` is under the project's own GitHub release path, which
/// is the only origin the updater will download an installer from: `1` for the
/// official prefix compared ignore-case, `0` otherwise - a unit outside ASCII in
/// the prefix position is `0`, which is what the managed comparer answers too -
/// and `-1` only for text that could not be read.
///
/// # Safety
/// `url` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_release_installer_url_is_official(url: *const u16) -> i32 {
    let Some(url) = read_bounded_utf16_units(url, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(Some(release_guard::installer_url_is_official(&url)))
}

/// Answers whether `commit` is a canonical forty-digit git object id, which is
/// the only upstream source the tweak importer accepts: `1` for a full id, `0`
/// for a shorter, longer or non-hexadecimal text, `-1` only for text that could
/// not be read.
///
/// # Safety
/// `commit` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_git_commit_is_canonical(commit: *const u16) -> i32 {
    let Some(commit) = read_bounded_utf16_units(commit, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(Some(release_guard::git_commit_is_canonical(&commit)))
}
