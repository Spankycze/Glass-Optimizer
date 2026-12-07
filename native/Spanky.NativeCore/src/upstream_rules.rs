//! Pure upstream-snapshot & GitHub integration validation rules for
//! `UpstreamSourceUpdateService`, `UpstreamUpdatePolicy`, and
//! `ChrisTitusIntegrationService` (Wave 13, ABI `0x000D9100`).

use std::panic::{catch_unwind, AssertUnwindSafe};

const TICKS_PER_HOUR: i64 = 3_600 * 10_000_000;
const TICKS_PER_DAY: i64 = 24 * TICKS_PER_HOUR;

#[inline]
fn is_ascii_hex_u16(unit: u16) -> bool {
    matches!(unit, 0x30..=0x39 | 0x41..=0x46 | 0x61..=0x66)
}

#[inline]
pub(crate) fn is_valid_commit_sha(units: &[u16]) -> bool {
    units.len() == 40 && units.iter().copied().all(is_ascii_hex_u16)
}

#[inline]
fn eq_ascii_ignore_case(a: &[u16], b: &[u16]) -> bool {
    if a.len() != b.len() {
        return false;
    }
    a.iter()
        .zip(b.iter())
        .all(|(&x, &y)| to_ascii_lower_u16(x) == to_ascii_lower_u16(y))
}

#[inline]
const fn to_ascii_lower_u16(unit: u16) -> u16 {
    if unit >= b'A' as u16 && unit <= b'Z' as u16 {
        unit + 32
    } else {
        unit
    }
}

/// Validates a ZIP entry path against leading `/` or `\` and `..` traversal
/// segments without allocating.
pub(crate) fn is_zip_entry_path_safe(units: &[u16]) -> bool {
    if units.is_empty() {
        return false;
    }
    if units[0] == b'/' as u16 || units[0] == b'\\' as u16 {
        return false;
    }
    let mut seg_start = 0usize;
    for (idx, &ch) in units.iter().enumerate() {
        if ch == b'/' as u16 || ch == b'\\' as u16 {
            if idx - seg_start == 2
                && units[seg_start] == b'.' as u16
                && units[seg_start + 1] == b'.' as u16
            {
                return false;
            }
            seg_start = idx + 1;
        }
    }
    !(units.len() - seg_start == 2
        && units[seg_start] == b'.' as u16
        && units[seg_start + 1] == b'.' as u16)
}

#[inline]
pub(crate) fn should_probe(
    force: bool,
    enabled: bool,
    has_snapshot: bool,
    has_checked: bool,
    checked_utc_ticks: i64,
    now_utc_ticks: i64,
) -> bool {
    if force {
        return true;
    }
    if !enabled {
        return false;
    }
    !has_snapshot
        || !has_checked
        || now_utc_ticks < checked_utc_ticks
        || now_utc_ticks - checked_utc_ticks >= TICKS_PER_HOUR
}

#[inline]
pub(crate) fn is_auto_update_due(
    enabled: bool,
    update_available: bool,
    last_attempt_ticks: i64,
    now_ticks: i64,
) -> bool {
    enabled
        && update_available
        && (last_attempt_ticks == 0
            || now_ticks < last_attempt_ticks
            || now_ticks - last_attempt_ticks >= TICKS_PER_DAY)
}

unsafe fn slice_from_raw<'a>(ptr: *const u16, len: i32) -> Option<&'a [u16]> {
    if len < 0 {
        return None;
    }
    if len == 0 {
        return Some(&[]);
    }
    if ptr.is_null() {
        return None;
    }
    Some(std::slice::from_raw_parts(ptr, len as usize))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_upstream_is_valid_commit_sha(ptr: *const u16, len: i32) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(units) = slice_from_raw(ptr, len) else {
            return -1;
        };
        if is_valid_commit_sha(units) {
            1
        } else {
            0
        }
    }))
    .unwrap_or(-1)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_upstream_is_zip_entry_path_safe(ptr: *const u16, len: i32) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(units) = slice_from_raw(ptr, len) else {
            return -1;
        };
        if is_zip_entry_path_safe(units) {
            1
        } else {
            0
        }
    }))
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_upstream_should_probe(
    force: u8,
    enabled: u8,
    has_snapshot: u8,
    has_checked: u8,
    checked_utc_ticks: i64,
    now_utc_ticks: i64,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if should_probe(
            force != 0,
            enabled != 0,
            has_snapshot != 0,
            has_checked != 0,
            checked_utc_ticks,
            now_utc_ticks,
        ) {
            1
        } else {
            0
        }
    }))
    .unwrap_or(-1)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_upstream_is_current_managed_install(
    installed_ptr: *const u16,
    installed_len: i32,
    remote_ptr: *const u16,
    remote_len: i32,
    healthy: u8,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if healthy == 0 {
            return 0;
        }
        let (Some(installed), Some(remote)) = (
            slice_from_raw(installed_ptr, installed_len),
            slice_from_raw(remote_ptr, remote_len),
        ) else {
            return -1;
        };
        if is_valid_commit_sha(installed)
            && is_valid_commit_sha(remote)
            && eq_ascii_ignore_case(installed, remote)
        {
            1
        } else {
            0
        }
    }))
    .unwrap_or(-1)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_upstream_has_new_commit(
    local_ptr: *const u16,
    local_len: i32,
    remote_ptr: *const u16,
    remote_len: i32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let (Some(local), Some(remote)) = (
            slice_from_raw(local_ptr, local_len),
            slice_from_raw(remote_ptr, remote_len),
        ) else {
            return -1;
        };
        if is_valid_commit_sha(local)
            && is_valid_commit_sha(remote)
            && !eq_ascii_ignore_case(local, remote)
        {
            1
        } else {
            0
        }
    }))
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_upstream_is_auto_update_due(
    enabled: u8,
    update_available: u8,
    last_attempt_ticks: i64,
    now_ticks: i64,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if is_auto_update_due(
            enabled != 0,
            update_available != 0,
            last_attempt_ticks,
            now_ticks,
        ) {
            1
        } else {
            0
        }
    }))
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn u16s(s: &str) -> Vec<u16> {
        s.encode_utf16().collect()
    }

    #[test]
    fn commit_sha_accepts_only_40_hex_chars() {
        assert!(is_valid_commit_sha(&u16s(
            "0123456789abcdefABCDEF0123456789abcdef01"
        )));
        assert!(!is_valid_commit_sha(&u16s("")));
        assert!(!is_valid_commit_sha(&u16s(&"a".repeat(39))));
        assert!(!is_valid_commit_sha(&u16s(&"a".repeat(41))));
        assert!(!is_valid_commit_sha(&u16s(&format!(
            "{}g",
            "a".repeat(39)
        ))));
    }

    #[test]
    fn zip_entry_path_safety_rejects_rooted_and_parent_traversal() {
        assert!(is_zip_entry_path_safe(&u16s("repo-main/src/file.ps1")));
        assert!(is_zip_entry_path_safe(&u16s("repo-main\\file..txt")));
        assert!(is_zip_entry_path_safe(&u16s("a/.../b")));
        assert!(!is_zip_entry_path_safe(&u16s("")));
        assert!(!is_zip_entry_path_safe(&u16s("/etc/passwd")));
        assert!(!is_zip_entry_path_safe(&u16s("\\Windows\\System32")));
        assert!(!is_zip_entry_path_safe(&u16s("../evil.ps1")));
        assert!(!is_zip_entry_path_safe(&u16s("a/../b.ps1")));
        assert!(!is_zip_entry_path_safe(&u16s("a\\..\\b.ps1")));
        assert!(!is_zip_entry_path_safe(&u16s("a/..")));
    }

    #[test]
    fn should_probe_enforces_force_enabled_snapshot_and_1h_ttl() {
        let t0 = 638_000_000_000_000_000i64;
        assert!(should_probe(true, false, true, true, t0, t0));
        assert!(!should_probe(false, false, false, false, t0, t0));
        assert!(should_probe(false, true, false, true, t0, t0));
        assert!(should_probe(false, true, true, false, 0, t0));
        assert!(should_probe(false, true, true, true, t0, t0 - 1));
        assert!(!should_probe(
            false,
            true,
            true,
            true,
            t0,
            t0 + TICKS_PER_HOUR - 1
        ));
        assert!(should_probe(false, true, true, true, t0, t0 + TICKS_PER_HOUR));
    }

    #[test]
    fn managed_install_and_auto_update_rules_match_contract() {
        let a = u16s(&"a".repeat(40));
        let a_upper = u16s(&"A".repeat(40));
        let b = u16s(&"b".repeat(40));
        unsafe {
            assert_eq!(
                spanky_upstream_is_current_managed_install(
                    a.as_ptr(),
                    40,
                    a_upper.as_ptr(),
                    40,
                    1
                ),
                1
            );
            assert_eq!(
                spanky_upstream_is_current_managed_install(a.as_ptr(), 40, b.as_ptr(), 40, 1),
                0
            );
            assert_eq!(
                spanky_upstream_is_current_managed_install(
                    a.as_ptr(),
                    40,
                    a_upper.as_ptr(),
                    40,
                    0
                ),
                0
            );
            assert_eq!(
                spanky_upstream_has_new_commit(a.as_ptr(), 40, b.as_ptr(), 40),
                1
            );
            assert_eq!(
                spanky_upstream_has_new_commit(a.as_ptr(), 40, a_upper.as_ptr(), 40),
                0
            );
            assert_eq!(spanky_upstream_has_new_commit(std::ptr::null(), 5, b.as_ptr(), 40), -1);
        }

        let t0 = 638_000_000_000_000_000i64;
        assert!(is_auto_update_due(true, true, 0, t0));
        assert!(!is_auto_update_due(false, true, 0, t0));
        assert!(!is_auto_update_due(true, false, 0, t0));
        assert!(!is_auto_update_due(true, true, t0, t0 + TICKS_PER_DAY - 1));
        assert!(is_auto_update_due(true, true, t0, t0 + TICKS_PER_DAY));
    }
}
