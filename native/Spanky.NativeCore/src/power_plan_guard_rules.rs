//! Pure validation, version-comparison, and argument-building rules for
//! `PowerPlanGuardService.cs` (Wave 12a, ABI `0x000D9000`).
//!
//! Task XML Exec ownership and status-log line parsing remain in `power_guard`
//! (no duplication). This module covers the remaining pure gates in
//! `PowerPlanGuardService.cs`:
//! - `spanky_ppg_is_host_version_current`: 3-part Major/Minor/Build version gate
//! - `spanky_ppg_build_create_arguments`: `schtasks.exe /Create` argument builder
//! - `spanky_ppg_validate_host_attributes`: directory/file reparse-point & dir gate

use std::mem::size_of;
use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::{read_bounded_utf16, write_text};

const MAX_VERSION_UNITS: usize = 128;
const MAX_GUID_UNITS: usize = 64;
const MAX_PATH_UNITS: usize = 4_096;

const TASK_NAME_LOGON: &str = "\\SpankyhoOptimizer-PowerPlanGuard";
const TASK_NAME_BOOT: &str = "\\SpankyhoOptimizer-PowerPlanGuard-Boot";
const GUARD_HOST_FLAG: &str = "--power-plan-guard";
const TRIGGER_LOGON: &str = "/SC ONLOGON /DELAY 0000:30";
const TRIGGER_BOOT: &str = "/SC ONSTART /DELAY 0000:15";

/// Win32 `FILE_ATTRIBUTE_DIRECTORY` (0x10).
const FILE_ATTRIBUTE_DIRECTORY: u32 = 0x0000_0010;
/// Win32 `FILE_ATTRIBUTE_REPARSE_POINT` (0x400).
const FILE_ATTRIBUTE_REPARSE_POINT: u32 = 0x0000_0400;

/// Host path attribute validation verdicts (`spanky_ppg_validate_host_attributes`).
pub const PPG_HOST_ATTR_OK: i32 = 0;
pub const PPG_HOST_ATTR_DIR_REPARSE: i32 = 1;
pub const PPG_HOST_ATTR_HOST_REPARSE_OR_DIR: i32 = 2;

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct PowerPlanGuardCreateParams {
    pub epp: i32,
    pub core_min: i32,
    pub inc_threshold: i32,
    pub dec_threshold: i32,
    pub perf_check_ms: i32,
    pub boot: u8,
    pub reserved0: u8,
    pub reserved1: u8,
    pub reserved2: u8,
}

const _: () = assert!(size_of::<PowerPlanGuardCreateParams>() == 24);

/// Parses a `.NET` `System.Version` string (`Major.Minor[.Build[.Revision]]`).
///
/// Mirrors `Version.TryParse` semantics:
/// - Requires 2, 3, or 4 dot-separated components.
/// - Each component is parsed as a non-negative `i32` (`NumberStyles.Integer`:
///   optional surrounding ASCII whitespace and optional leading `'+'`).
/// - Omitted `Build` / `Revision` default to `-1`.
fn parse_dotnet_version(raw: &str) -> Option<(i32, i32, i32, i32)> {
    let mut parts = [0i32; 4];
    let mut count = 0usize;
    for segment in raw.split('.') {
        if count >= 4 {
            return None;
        }
        let trimmed =
            segment.trim_matches(|c: char| matches!(c, ' ' | '\t' | '\r' | '\n' | '\x0B' | '\x0C'));
        let digits = trimmed.strip_prefix('+').unwrap_or(trimmed);
        if digits.is_empty() || !digits.bytes().all(|b| b.is_ascii_digit()) {
            return None;
        }
        let parsed = digits.parse::<i32>().ok()?;
        if parsed < 0 {
            return None;
        }
        parts[count] = parsed;
        count += 1;
    }
    if count < 2 {
        return None;
    }
    let build = if count >= 3 { parts[2] } else { -1 };
    let revision = if count >= 4 { parts[3] } else { -1 };
    Some((parts[0], parts[1], build, revision))
}

/// Compares `host_version` against `app_version` on `(Major, Minor, Build)` only.
///
/// Mirrors `PowerPlanGuardService.IsGuardHostVersionCurrent`:
/// `host.Major > app.Major || (host.Major == app.Major && (host.Minor > app.Minor || (host.Minor == app.Minor && host.Build >= app.Build)))`.
fn is_host_version_current_str(host_version: &str, app_version: &str) -> bool {
    let (Some(host), Some(app)) = (
        parse_dotnet_version(host_version),
        parse_dotnet_version(app_version),
    ) else {
        return false;
    };
    host.0 > app.0 || (host.0 == app.0 && (host.1 > app.1 || (host.1 == app.1 && host.2 >= app.2)))
}

/// Builds the `schtasks.exe /Create` argument string for the Power Plan Guard task.
///
/// Mirrors `PowerPlanGuardService.BuildCreateArguments(normalizedGuid, hostPath, boot, adaptive)`.
fn build_create_arguments_str(
    normalized_guid: &str,
    host_path: &str,
    params: &PowerPlanGuardCreateParams,
) -> Option<String> {
    if normalized_guid.is_empty() || host_path.is_empty() {
        return None;
    }
    let task_command = format!(
        "\"{host_path}\" {GUARD_HOST_FLAG} {normalized_guid} {} {} {} {} {}",
        params.epp,
        params.core_min,
        params.inc_threshold,
        params.dec_threshold,
        params.perf_check_ms,
    );
    let escaped_command = task_command.replace('"', "\\\"");
    let is_boot = params.boot != 0;
    let task_name = if is_boot {
        TASK_NAME_BOOT
    } else {
        TASK_NAME_LOGON
    };
    let trigger = if is_boot { TRIGGER_BOOT } else { TRIGGER_LOGON };
    Some(format!(
        "/Create /F /TN \"{task_name}\" {trigger} /RU SYSTEM /RL HIGHEST /TR \"{escaped_command}\""
    ))
}

/// Validates directory and host file attributes against reparse points and directories.
///
/// Mirrors `PowerPlanGuardService.EnsureGuardHostPathSafe`.
fn validate_host_attributes_pure(
    dir_attributes: u32,
    host_attributes: u32,
    has_link_target: bool,
) -> i32 {
    if (dir_attributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0 {
        return PPG_HOST_ATTR_DIR_REPARSE;
    }
    if (host_attributes & (FILE_ATTRIBUTE_REPARSE_POINT | FILE_ATTRIBUTE_DIRECTORY)) != 0
        || has_link_target
    {
        return PPG_HOST_ATTR_HOST_REPARSE_OR_DIR;
    }
    PPG_HOST_ATTR_OK
}

/// Returns `1` if `host_version >= app_version` on `(Major, Minor, Build)`,
/// `0` if older or unparseable, or `-1` on null/over-limit pointer or panic.
///
/// # Safety
/// `host_version` and `app_version` must be NUL-terminated UTF-16 strings.
#[no_mangle]
pub unsafe extern "C" fn spanky_ppg_is_host_version_current(
    host_version: *const u16,
    app_version: *const u16,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if host_version.is_null() || app_version.is_null() {
            return -1;
        }
        // Empty string is valid input (returns 0, not current); only missing NUL inside limit returns -1.
        let Some(host_units) = crate::read_bounded_utf16_units(host_version, MAX_VERSION_UNITS)
        else {
            return -1;
        };
        let Some(app_units) = crate::read_bounded_utf16_units(app_version, MAX_VERSION_UNITS)
        else {
            return -1;
        };
        let host_str = String::from_utf16_lossy(&host_units);
        let app_str = String::from_utf16_lossy(&app_units);
        i32::from(is_host_version_current_str(&host_str, &app_str))
    }))
    .unwrap_or(-1)
}

/// Formats `schtasks.exe /Create` arguments into a caller-supplied UTF-8 buffer.
///
/// Two-step UTF-8 ABI (`crate::write_text`):
/// - Returns written byte count (`>= 0`) on success (NUL-terminated).
/// - Returns `-(required_capacity)` when `buffer` is null or `capacity` is too small.
/// - Returns `-1` on invalid arguments or panic.
///
/// # Safety
/// `normalized_guid` and `host_path` must be NUL-terminated UTF-16 strings.
/// `params` must be aligned and readable.
/// `buffer` must be writable for `capacity` bytes unless null.
#[no_mangle]
pub unsafe extern "C" fn spanky_ppg_build_create_arguments(
    normalized_guid: *const u16,
    host_path: *const u16,
    params: *const PowerPlanGuardCreateParams,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    catch_unwind(AssertUnwindSafe(|| {
        if params.is_null() || !params.is_aligned() {
            return -1;
        }
        let Some(guid) = read_bounded_utf16(normalized_guid, MAX_GUID_UNITS) else {
            return -1;
        };
        let Some(host) = read_bounded_utf16(host_path, MAX_PATH_UNITS) else {
            return -1;
        };
        // SAFETY: `params` was checked non-null and aligned above.
        let p = *params;
        let Some(rendered) = build_create_arguments_str(&guid, &host, &p) else {
            return -1;
        };
        write_text(&rendered, buffer, capacity)
    }))
    .unwrap_or(-1)
}

/// Validates host directory and binary attributes against reparse points and directories.
///
/// Returns `0` (`PPG_HOST_ATTR_OK`), `1` (`PPG_HOST_ATTR_DIR_REPARSE`),
/// `2` (`PPG_HOST_ATTR_HOST_REPARSE_OR_DIR`), or `-1` on panic.
#[no_mangle]
pub extern "C" fn spanky_ppg_validate_host_attributes(
    dir_attributes: u32,
    host_attributes: u32,
    has_link_target: u8,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        validate_host_attributes_pure(dir_attributes, host_attributes, has_link_target != 0)
    }))
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn to_utf16_nul(s: &str) -> Vec<u16> {
        let mut out: Vec<u16> = s.encode_utf16().collect();
        out.push(0);
        out
    }

    #[test]
    fn host_version_compares_major_minor_build_ignoring_fourth_part() {
        assert!(is_host_version_current_str("17.16.0.0", "17.16.0"));
        assert!(is_host_version_current_str("17.16.0", "17.16.0.99"));
        assert!(is_host_version_current_str("17.16.1.0", "17.16.0"));
        assert!(is_host_version_current_str("17.17.0.0", "17.16.9"));
        assert!(is_host_version_current_str("18.0.0.0", "17.99.99"));
        assert!(!is_host_version_current_str("17.15.9.0", "17.16.0"));
        assert!(!is_host_version_current_str("17.16.0.9", "17.16.1"));
        assert!(!is_host_version_current_str("16.99.99.0", "17.0.0"));
    }

    #[test]
    fn host_version_handles_two_part_and_invalid_strings() {
        assert!(is_host_version_current_str("17.1", "17.1"));
        assert!(is_host_version_current_str("17.1.0", "17.1"));
        assert!(!is_host_version_current_str("17.1", "17.1.0"));
        assert!(!is_host_version_current_str("", "17.16.0"));
        assert!(!is_host_version_current_str("17", "17.16.0"));
        assert!(!is_host_version_current_str("17.16.0.0.1", "17.16.0"));
        assert!(!is_host_version_current_str("-1.0.0", "17.16.0"));
        assert!(!is_host_version_current_str("17.abc.0", "17.16.0"));
    }

    #[test]
    fn host_version_ffi_matches_pure_logic() {
        let host = to_utf16_nul("17.16.2.0");
        let app = to_utf16_nul("17.16.2");
        let older = to_utf16_nul("17.16.1.9");
        let empty = to_utf16_nul("");
        unsafe {
            assert_eq!(
                spanky_ppg_is_host_version_current(host.as_ptr(), app.as_ptr()),
                1
            );
            assert_eq!(
                spanky_ppg_is_host_version_current(older.as_ptr(), app.as_ptr()),
                0
            );
            assert_eq!(
                spanky_ppg_is_host_version_current(empty.as_ptr(), app.as_ptr()),
                0
            );
            assert_eq!(
                spanky_ppg_is_host_version_current(std::ptr::null(), app.as_ptr()),
                -1
            );
        }
    }

    #[test]
    fn build_create_arguments_matches_logon_and_boot_shapes() {
        let guid = "11111111-2222-3333-4444-555555555555";
        let host = r"C:\Program Files\Spankyho Optimizer\SpankyhoOptimizer.RuntimeHost.exe";
        let logon_params = PowerPlanGuardCreateParams {
            epp: 23,
            core_min: 31,
            inc_threshold: 37,
            dec_threshold: 41,
            perf_check_ms: 43,
            boot: 0,
            reserved0: 0,
            reserved1: 0,
            reserved2: 0,
        };
        let logon = build_create_arguments_str(guid, host, &logon_params);
        assert_eq!(
            logon.as_deref(),
            Some(
                r#"/Create /F /TN "\SpankyhoOptimizer-PowerPlanGuard" /SC ONLOGON /DELAY 0000:30 /RU SYSTEM /RL HIGHEST /TR "\"C:\Program Files\Spankyho Optimizer\SpankyhoOptimizer.RuntimeHost.exe\" --power-plan-guard 11111111-2222-3333-4444-555555555555 23 31 37 41 43""#
            )
        );

        let boot_params = PowerPlanGuardCreateParams {
            boot: 1,
            ..logon_params
        };
        let boot = build_create_arguments_str(guid, host, &boot_params);
        assert_eq!(
            boot.as_deref(),
            Some(
                r#"/Create /F /TN "\SpankyhoOptimizer-PowerPlanGuard-Boot" /SC ONSTART /DELAY 0000:15 /RU SYSTEM /RL HIGHEST /TR "\"C:\Program Files\Spankyho Optimizer\SpankyhoOptimizer.RuntimeHost.exe\" --power-plan-guard 11111111-2222-3333-4444-555555555555 23 31 37 41 43""#
            )
        );
    }

    #[test]
    fn build_create_arguments_ffi_two_step_buffer() {
        let guid = to_utf16_nul("11111111-2222-3333-4444-555555555555");
        let host =
            to_utf16_nul(r"C:\Program Files\Spankyho Optimizer\SpankyhoOptimizer.RuntimeHost.exe");
        let params = PowerPlanGuardCreateParams {
            epp: 20,
            core_min: 100,
            inc_threshold: 10,
            dec_threshold: 8,
            perf_check_ms: 15,
            boot: 0,
            reserved0: 0,
            reserved1: 0,
            reserved2: 0,
        };
        unsafe {
            let needed = spanky_ppg_build_create_arguments(
                guid.as_ptr(),
                host.as_ptr(),
                &params,
                std::ptr::null_mut(),
                0,
            );
            assert!(needed < -1);
            let cap = (-needed) as usize;
            let mut buf = vec![0u8; cap];
            let written = spanky_ppg_build_create_arguments(
                guid.as_ptr(),
                host.as_ptr(),
                &params,
                buf.as_mut_ptr(),
                buf.len(),
            );
            assert_eq!(written as usize, cap - 1);
            assert_eq!(buf[written as usize], 0);
            let text = std::str::from_utf8(&buf[..written as usize]).unwrap_or("");
            assert!(text.contains("/SC ONLOGON /DELAY 0000:30"));
            assert!(text.contains(
                "--power-plan-guard 11111111-2222-3333-4444-555555555555 20 100 10 8 15"
            ));
        }
    }

    #[test]
    fn validate_host_attributes_rejects_reparse_directory_and_link_target() {
        assert_eq!(
            spanky_ppg_validate_host_attributes(0x10, 0x20, 0),
            PPG_HOST_ATTR_OK
        );
        assert_eq!(
            spanky_ppg_validate_host_attributes(0x410, 0x20, 0),
            PPG_HOST_ATTR_DIR_REPARSE
        );
        assert_eq!(
            spanky_ppg_validate_host_attributes(0x10, 0x420, 0),
            PPG_HOST_ATTR_HOST_REPARSE_OR_DIR
        );
        assert_eq!(
            spanky_ppg_validate_host_attributes(0x10, 0x10, 0),
            PPG_HOST_ATTR_HOST_REPARSE_OR_DIR
        );
        assert_eq!(
            spanky_ppg_validate_host_attributes(0x10, 0x20, 1),
            PPG_HOST_ATTR_HOST_REPARSE_OR_DIR
        );
    }
}
