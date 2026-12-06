use crate::storage_volumes::rooted_extended_path;
use crate::{
    archive_tree, bounded_utf16_or_empty, clixml, critical_service, default_guard, entry_guard,
    grouping, labels, launcher_names, name_rules, privileged_gate, protected_names,
    read_bounded_utf16, read_bounded_utf16_units, release_guard, safety_tiers, startup_command,
    task_command, tool_output, verdict, worker_actions, write_text, TOOL_OUTPUT_LIMIT,
};


/// Names one power-setting value the way the state list shows it, as
/// NUL-terminated UTF-8. `has_value` is zero for a setting the active plan does
/// not carry, which is not the same answer as a zero value.
///
/// `-1` means no verdict and the caller keeps its own wording: the identifier is
/// missing, too long to be one, or a setting this table does not know.
///
/// # Safety
/// `id` must be null or point to readable NUL-terminated UTF-16, and `buffer`
/// must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_format_power_value_utf8(
    id: *const u16,
    value: i32,
    has_value: i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(id) = read_bounded_utf16(id, 127) else {
        return -1;
    };
    match labels::power_value(&id, (has_value != 0).then_some(value)) {
        Some(text) => write_text(&text, buffer, capacity),
        None => -1,
    }
}

/// Names one interrupt affinity policy, as NUL-terminated UTF-8. `has_value` is
/// zero for a device that sets no policy at all, which the list labels with the
/// Windows default rather than with a number.
///
/// # Safety
/// `buffer` must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_format_interrupt_policy_utf8(
    policy: i32,
    has_value: i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    write_text(
        &labels::interrupt_policy((has_value != 0).then_some(policy)),
        buffer,
        capacity,
    )
}

/// Groups a device for the interrupt-affinity list, as NUL-terminated UTF-8.
/// Only devices whose affinity is worth reading carry a group, so an empty
/// answer is the verdict "this device is not in the list" - the caller must not
/// read it as a missing one, which is `-1`.
///
/// A text with no terminator inside its bound is `-1`: the marshaller always
/// supplies one, so that answer means the caller handed over something the
/// device registry cannot hold and the rule must not guess about.
///
/// # Safety
/// `class` and `name` must be null or point to readable NUL-terminated UTF-16,
/// and `buffer` must be null for a size query or point to `capacity` writable
/// bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_classify_interrupt_device_utf8(
    class: *const u16,
    name: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let class = bounded_utf16_or_empty(class, 4_095);
    let name = bounded_utf16_or_empty(name, 65_535);
    let Some(class) = class else { return -1 };
    let Some(name) = name else { return -1 };
    write_text(
        grouping::interrupt_category(&class, &name),
        buffer,
        capacity,
    )
}

/// Answers the `bcdedit` question the `sys.hypervisor` tweak asks: is the
/// hypervisor launch type switched off on a line of its own.
///
/// `1` is off, `0` is not off, and `-1` is no verdict - the text is missing,
/// too long to be tool output, or carries a character the two regular
/// expression engines could read differently, in which case the caller keeps
/// its own rule.
///
/// # Safety
/// `text` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_bcd_hypervisor_off(text: *const u16) -> i32 {
    let Some(units) = read_bounded_utf16_units(text, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(tool_output::hypervisor_launch_off(&units))
}

/// Answers the repair-diagnostics question about a BCD timer override: the
/// dynamic-tick line switched on, or the platform-clock line carrying any of
/// its four values.
///
/// # Safety
/// `text` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_bcd_timer_override(text: *const u16) -> i32 {
    let Some(units) = read_bounded_utf16_units(text, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(tool_output::bcd_timer_override(&units))
}

/// Answers the `netsh` question about an IPv6 transition or privacy component
/// having been disabled on the same line it names itself.
///
/// # Safety
/// `text` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_ipv6_transition_disabled(text: *const u16) -> i32 {
    let Some(units) = read_bounded_utf16_units(text, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(tool_output::ipv6_transition_disabled(&units))
}

/// Reads the Google Drive file identifiers a Guru3D thread links, as one
/// identifier per newline-terminated UTF-8 row.
///
/// An empty answer is the verdict "this page links no Drive file", which is
/// what the managed scan answers for a page without the link prefix.
///
/// # Safety
/// `html` must point to readable NUL-terminated UTF-16, and `buffer` must be
/// null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_google_drive_file_ids_utf8(
    html: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(units) = read_bounded_utf16_units(html, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    match tool_output::google_drive_file_ids(&units) {
        Some(rows) => write_text(&rows, buffer, capacity),
        None => -1,
    }
}

/// Names the CPU architecture the way the profile table shows it, as
/// NUL-terminated UTF-8, out of the processor name and the vendor string WMI
/// reported.
///
/// `-1` means no verdict and the caller keeps its own rule: a missing or
/// oversized text, or one whose character classes the two engines could answer
/// differently.
///
/// # Safety
/// `cpu` and `vendor` must point to readable NUL-terminated UTF-16, and
/// `buffer` must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_cpu_architecture_utf8(
    cpu: *const u16,
    vendor: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(cpu) = read_bounded_utf16_units(cpu, 4_095) else {
        return -1;
    };
    let Some(vendor) = read_bounded_utf16_units(vendor, 255) else {
        return -1;
    };
    match tool_output::cpu_architecture(&cpu, &vendor) {
        Some(label) => write_text(label, buffer, capacity),
        None => -1,
    }
}

/// Cleans the message a PowerShell host wrote with its streams redirected: the
/// CLIXML envelope decoded to the text the UI shows, as NUL-terminated UTF-8.
///
/// An empty answer is the verdict "this message leaves nothing to show", which
/// is what the managed pipeline answers for blank or fully escaped text. `-1`
/// means no verdict and the caller keeps its own pipeline: a missing or
/// oversized message, one carrying a character the case or digit models could
/// read differently, an entity body the managed parser would accept as
/// whitespace, or a decode that would hand back NUL.
///
/// # Safety
/// `text` must point to readable NUL-terminated UTF-16, and `buffer` must be
/// null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_clean_powershell_message_utf8(
    text: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(units) = read_bounded_utf16_units(text, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    match clixml::clean_powershell_message(&units) {
        Some(message) => write_text(&message, buffer, capacity),
        None => -1,
    }
}

// SAFETY: The caller provides a readable terminated UTF-16 input and writable output buffer.
#[no_mangle]
pub(crate) unsafe extern "C" fn spanky_normalize_nvidia_version_utf8(
    raw: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(units) = read_bounded_utf16_units(raw, 4_095) else {
        return -1;
    };
    match tool_output::normalize_nvidia_version(&units) {
        Some(version) => write_text(&version, buffer, capacity),
        None => -1,
    }
}

#[no_mangle]
pub(crate) extern "C" fn spanky_gpu_version_newer(
    c0: i32,
    c1: i32,
    c2: i32,
    c3: i32,
    i0: i32,
    i1: i32,
    i2: i32,
    i3: i32,
) -> i32 {
    i32::from((c0, c1, c2, c3) > (i0, i1, i2, i3))
}

// SAFETY: The caller provides a readable terminated UTF-16 input and writable output buffer.
#[no_mangle]
pub(crate) unsafe extern "C" fn spanky_make_absolute_guru3d_utf8(
    href: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(units) = read_bounded_utf16_units(href, 4_095) else {
        return -1;
    };
    match tool_output::make_absolute_guru3d(&units) {
        Some(url) => write_text(&url, buffer, capacity),
        None => -1,
    }
}

/// Collapses every run of characters a cache file name cannot carry into one
/// underscore, as NUL-terminated UTF-8 - the release-source half of a cached
/// driver package name.
///
/// # Safety
/// `source` must point to readable NUL-terminated UTF-16, and `buffer` must be
/// null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_sanitize_release_source_utf8(
    source: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(units) = read_bounded_utf16_units(source, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    write_text(
        &tool_output::sanitize_release_source(&units),
        buffer,
        capacity,
    )
}

/// Reads the direct executable target a Windows Run entry names, after the
/// environment block has been substituted and the `.exe` boundary found, as
/// NUL-terminated UTF-8.
///
/// An empty answer is the verdict "this command names no direct executable",
/// which is what the managed scan returns as null for a relative or shell
/// wrapper command. `-1` means no verdict and the caller keeps its own scan.
/// The path-shaped guards that follow - fully qualified, an `.exe` extension,
/// no UNC - stay with the caller either way.
///
/// # Safety
/// `command` must point to readable NUL-terminated UTF-16, and `buffer` must be
/// null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_startup_executable_utf8(
    command: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(units) = read_bounded_utf16_units(command, 32_767) else {
        return -1;
    };
    match startup_command::executable_candidate(&units) {
        Some(Some(candidate)) => write_text(&candidate, buffer, capacity),
        Some(None) => write_text("", buffer, capacity),
        None => -1,
    }
}

/// Reads the first Task Scheduler `Command` element as managed-compatible UTF-8.
/// `-1` means no verdict, so the caller keeps its managed file read.
///
/// # Safety
/// `path` must point to readable NUL-terminated UTF-16, and `buffer` must be null
/// for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_task_command_utf8(
    path: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    std::panic::catch_unwind(|| {
        let Some(units) = read_bounded_utf16_units(path, 32_767) else {
            return -1;
        };
        let Some(command) = task_command::read_command(&units) else {
            return -1;
        };
        unsafe { write_text(&command, buffer, capacity) }
    })
    .unwrap_or(-1)
}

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

/// Answers whether `instance_id` names a device on one of the two buses whose
/// disconnected members the app may remove: `1` for `USB\` or `HID\` in any
/// ASCII case, `0` for anything the managed pattern refuses - a shorter id, a
/// missing separator, a unit outside ASCII in a letter position - and `-1` only
/// for text that could not be read. Whether the device is really disconnected
/// is a fresh inventory read and stays with the caller.
///
/// # Safety
/// `instance_id` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_device_instance_id_is_bus_enumeration(
    instance_id: *const u16,
) -> i32 {
    let Some(instance_id) = read_bounded_utf16_units(instance_id, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(Some(name_rules::instance_id_is_bus_enumeration(
        &instance_id,
    )))
}

/// Answers the three text conjuncts of an update manifest that has to be
/// verified before its asset is downloaded and run: `1` when the algorithm is
/// the GitHub asset checksum, the signature carries something and the digest is
/// sixty-four hexadecimal units, `0` for a manifest the managed rule refuses,
/// `-1` for text that could not be read. The official release binding that makes
/// the fourth conjunct asks `Uri` how a URL is built and stays with the caller.
///
/// # Safety
/// `algorithm`, `signature` and `digest` must point to readable NUL-terminated
/// UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_github_asset_manifest_is_verifiable(
    algorithm: *const u16,
    signature: *const u16,
    digest: *const u16,
) -> i32 {
    let Some(algorithm) = read_bounded_utf16_units(algorithm, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(signature) = read_bounded_utf16_units(signature, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(digest) = read_bounded_utf16_units(digest, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(release_guard::github_asset_manifest_is_verifiable(
        &algorithm, &signature, &digest,
    ))
}

/// Answers `LauncherProcessMatcher.StartupMatches` for one startup entry: `1`
/// when the entry is the launcher's own and its enabled state may be written,
/// `0` for an entry the managed rule leaves alone, and `-1` for an entry whose
/// match cannot be settled here - a launcher or process name outside ASCII, or
/// a name list the reader could not take in whole. `process_names` is the
/// launcher's own list, one name to a LF-separated line.
///
/// # Safety
/// Every pointer must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_launcher_startup_matches(
    launcher: *const u16,
    process_names: *const u16,
    entry_name: *const u16,
    command: *const u16,
) -> i32 {
    let Some(launcher) = read_bounded_utf16_units(launcher, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(process_names) = read_bounded_utf16_units(process_names, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(entry_name) = read_bounded_utf16_units(entry_name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(command) = read_bounded_utf16_units(command, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(launcher_names::startup_matches(
        &launcher,
        &process_names,
        &entry_name,
        &command,
    ))
}

/// Answers `GpuDriverService.IsExostenzaCompatible`: `1` for a GeForce RTX card
/// the helper may be offered to, `0` for any other vendor or model - an
/// accented device name is `0`, not a refusal, because neither engine folds it
/// onto the ASCII needles - and `-1` only for text that could not be read.
///
/// # Safety
/// `vendor` and `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_gpu_supports_exostenza(
    vendor: *const u16,
    name: *const u16,
) -> i32 {
    let Some(vendor) = read_bounded_utf16_units(vendor, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(Some(tool_output::gpu_supports_exostenza(&vendor, &name)))
}

/// Answers whether `name` is one of the cache directories the temporary sweep
/// must never delete: `1` for a protected store, `0` for an ordinary folder it
/// may clean, `-1` for a name holding a unit at or above U+007F, whose case the
/// managed comparison decides on its own. The caller hands over the name it has
/// already taken out of the path, so path grammar stays managed.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_temp_cache_directory_is_protected(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(protected_names::cache_directory_is_protected(&name))
}

/// Answers whether `name` is a component the running build has retired, which
/// is the text half of the catalog's version-aware discovery: `1` for a retired
/// identity, `0` for one it still offers, `-1` for a name outside ASCII. The
/// `build >= 26100` gate belongs to the caller and is not part of this answer.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_service_component_is_retired(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(protected_names::retired_component_matches(&name))
}

/// Answers whether `name` is one of the two directory names the startup cleanup
/// may treat as its own old data root: `1` for a recognised name, `0` for any
/// other text, `-1` for a name outside ASCII. This is only the name test - the
/// reparse point and the emptiness check that make the delete safe stay with
/// the directory itself.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_legacy_root_name_is_recognized(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(protected_names::legacy_root_name_is_recognized(&name))
}

/// Answers `TaskSafetyService.Classify` as the tier the caller casts to its
/// enum: `2` for a task that must stay enabled, `1` for maintenance the user
/// may stop only by replacing it, `0` for everything else, `-1` only when the
/// text could not be read. The reason strings that go with a tier are the
/// caller's, and a non-ASCII path is answered rather than declined because no
/// ASCII prefix matches it in either engine.
///
/// # Safety
/// `path` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_task_path_safety_level(path: *const u16) -> i32 {
    let Some(path) = read_bounded_utf16_units(path, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    safety_tiers::task_path_level(&path)
}

/// Answers `ServiceSafetyService.Classify`, suffix rule included: `2` for a
/// service whose stop takes down the session, `1` for one tied to a feature or
/// to hardware, `0` for a name neither table holds, `-1` only for unreadable
/// text. A per-user instance name is graded by its base name here exactly as
/// the managed rule strips it first.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_service_name_safety_level(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    safety_tiers::service_name_level(&name)
}

/// Answers `AiAutomaticMutationGuard.IsProtectedManualSection`: `1` when the
/// section is one of the four the user reserved or the group names Explorer,
/// `0` for any other text, `-1` for text that could not be read. Whether the
/// tweak is tuner-owned at all is the other half of the caller's rule.
///
/// # Safety
/// `section` and `group` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_tweak_section_is_manual(
    section: *const u16,
    group: *const u16,
) -> i32 {
    let Some(section) = read_bounded_utf16_units(section, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(group) = read_bounded_utf16_units(group, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(safety_tiers::section_is_manual_only(&section, &group))
}

/// Answers `AiAutomaticMutationGuard.IsAiOwnedMutation`: `1` for an id the
/// automatic tuner owns, `0` for any other id, `-1` for unreadable text.
///
/// # Safety
/// `id` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_tweak_id_is_owned(id: *const u16) -> i32 {
    let Some(id) = read_bounded_utf16_units(id, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(safety_tiers::id_is_ai_owned(&id))
}
