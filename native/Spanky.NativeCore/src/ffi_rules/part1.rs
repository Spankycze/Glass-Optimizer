use super::*;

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
