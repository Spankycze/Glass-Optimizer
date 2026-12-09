//! HKCU Run startup slot, commit identity and restore identity rules.

use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::read_bounded_utf16_units;

use super::super::{flag, MAX_TEXT_UNITS};
use super::text::{equals_ascii_ci_bytes, equals_ordinal_ci};

pub(crate) const REGISTRY_VIEW_DEFAULT: i32 = 0;
pub(crate) const REGISTRY_VIEW_64: i32 = 256;
pub(crate) const REGISTRY_VIEW_32: i32 = 512;

fn view_name_ascii(view: i32) -> Option<&'static [u8]> {
    match view {
        REGISTRY_VIEW_DEFAULT => Some(b"Default"),
        REGISTRY_VIEW_64 => Some(b"Registry64"),
        REGISTRY_VIEW_32 => Some(b"Registry32"),
        _ => None,
    }
}

fn build_expected_startup_id_units(
    view_ascii: &[u8],
    run_path: &[u16],
    disabled_suffix: bool,
    name: &[u16],
) -> Vec<u16> {
    let prefix = b"CurrentUser|";
    let suffix = if disabled_suffix {
        b"\\SpankyhoDisabled" as &[u8]
    } else {
        b"" as &[u8]
    };
    let cap = prefix.len() + view_ascii.len() + 1 + run_path.len() + suffix.len() + 1 + name.len();
    let mut out = Vec::with_capacity(cap);
    for &b in prefix {
        out.push(b as u16);
    }
    for &b in view_ascii {
        out.push(b as u16);
    }
    out.push(b'|' as u16);
    out.extend_from_slice(run_path);
    for &b in suffix {
        out.push(b as u16);
    }
    out.push(b'|' as u16);
    out.extend_from_slice(name);
    out
}

/// Checks whether a startup entry occupies the same HKCU Registry slot as an owner.
///
/// # Safety
/// Non-null string pointers must be NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_third_party_is_same_startup_slot(
    source_kind: *const u16,
    is_current_user: u8,
    row_view: i32,
    owner_view: i32,
    row_name: *const u16,
    owner_name: *const u16,
    row_run_path: *const u16,
    owner_run_path: *const u16,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(cur_user) = flag(is_current_user) else {
            return -1;
        };
        if !cur_user || row_view != owner_view {
            return 0;
        }
        let (Some(sk), Some(rn), Some(on), Some(rp), Some(op)) = (
            read_bounded_utf16_units(source_kind, MAX_TEXT_UNITS),
            read_bounded_utf16_units(row_name, MAX_TEXT_UNITS),
            read_bounded_utf16_units(owner_name, MAX_TEXT_UNITS),
            read_bounded_utf16_units(row_run_path, MAX_TEXT_UNITS),
            read_bounded_utf16_units(owner_run_path, MAX_TEXT_UNITS),
        ) else {
            return -1;
        };
        if !equals_ascii_ci_bytes(&sk, b"registry") {
            return 0;
        }
        let (Some(name_eq), Some(path_eq)) =
            (equals_ordinal_ci(&rn, &on), equals_ordinal_ci(&rp, &op))
        else {
            return -1;
        };
        i32::from(name_eq && path_eq)
    }))
    .unwrap_or(-1)
}

/// Validates the pure HKCU Run commit identity invariants for `CanCommitOwnedStartup`.
///
/// # Safety
/// String pointers must be NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_third_party_validate_startup_commit_identity(
    enabled: u8,
    is_current_user: u8,
    view: i32,
    run_path: *const u16,
    name: *const u16,
    entry_id: *const u16,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let (Some(en), Some(cur_user)) = (flag(enabled), flag(is_current_user)) else {
            return -1;
        };
        if !en || !cur_user {
            return 0;
        }
        let Some(view_ascii) = view_name_ascii(view) else {
            return -1;
        };
        let (Some(rp), Some(nm), Some(id)) = (
            read_bounded_utf16_units(run_path, MAX_TEXT_UNITS),
            read_bounded_utf16_units(name, MAX_TEXT_UNITS),
            read_bounded_utf16_units(entry_id, MAX_TEXT_UNITS),
        ) else {
            return -1;
        };
        if !equals_ascii_ci_bytes(&rp, b"software\\microsoft\\windows\\currentversion\\run") {
            return 0;
        }
        let expected = build_expected_startup_id_units(view_ascii, &rp, false, &nm);
        match equals_ordinal_ci(&id, &expected) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    }))
    .unwrap_or(-1)
}

/// Validates the pure HKCU Run\SpankyhoDisabled restore identity invariants for `CanRestoreOwnedStartup`.
///
/// # Safety
/// String pointers must be NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_third_party_validate_startup_restore_identity(
    owner_is_startup: u8,
    owner_original_enabled: u8,
    entry_enabled: u8,
    entry_is_current_user: u8,
    entry_view: i32,
    owner_view: i32,
    owner_run_path: *const u16,
    entry_run_path: *const u16,
    owner_name: *const u16,
    entry_name: *const u16,
    owner_command: *const u16,
    entry_command: *const u16,
    owner_id: *const u16,
    entry_id: *const u16,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let (Some(is_startup), Some(orig_en), Some(ent_en), Some(cur_user)) = (
            flag(owner_is_startup),
            flag(owner_original_enabled),
            flag(entry_enabled),
            flag(entry_is_current_user),
        ) else {
            return -1;
        };
        if !is_startup || !orig_en || ent_en || !cur_user || entry_view != owner_view {
            return 0;
        }
        let Some(view_ascii) = view_name_ascii(entry_view) else {
            return -1;
        };
        let (
            Some(orp),
            Some(erp),
            Some(onm),
            Some(enm),
            Some(ocmd),
            Some(ecmd),
            Some(oid),
            Some(eid),
        ) = (
            read_bounded_utf16_units(owner_run_path, MAX_TEXT_UNITS),
            read_bounded_utf16_units(entry_run_path, MAX_TEXT_UNITS),
            read_bounded_utf16_units(owner_name, MAX_TEXT_UNITS),
            read_bounded_utf16_units(entry_name, MAX_TEXT_UNITS),
            read_bounded_utf16_units(owner_command, MAX_TEXT_UNITS),
            read_bounded_utf16_units(entry_command, MAX_TEXT_UNITS),
            read_bounded_utf16_units(owner_id, MAX_TEXT_UNITS),
            read_bounded_utf16_units(entry_id, MAX_TEXT_UNITS),
        )
        else {
            return -1;
        };
        if !equals_ascii_ci_bytes(&orp, b"software\\microsoft\\windows\\currentversion\\run") {
            return 0;
        }
        if ecmd != ocmd {
            return 0;
        }
        let expected_owner_id = build_expected_startup_id_units(view_ascii, &erp, false, &enm);
        let expected_entry_id = build_expected_startup_id_units(view_ascii, &erp, true, &enm);
        let (Some(rp_eq), Some(nm_eq), Some(oid_eq), Some(eid_eq)) = (
            equals_ordinal_ci(&erp, &orp),
            equals_ordinal_ci(&enm, &onm),
            equals_ordinal_ci(&oid, &expected_owner_id),
            equals_ordinal_ci(&eid, &expected_entry_id),
        ) else {
            return -1;
        };
        i32::from(rp_eq && nm_eq && oid_eq && eid_eq)
    }))
    .unwrap_or(-1)
}
