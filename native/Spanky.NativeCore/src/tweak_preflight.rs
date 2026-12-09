//! Pure batch conflict, dependency, and drift watchdog rules.
//!
//! Mirrors `TweakPreflightService.cs` (`FindBatchConflicts`, `FindDependencyBlocks`)
//! and `TweakDriftWatchdogService.cs` (`IsVerifiedClean`, `FormatDriftSummary`).

use std::collections::{HashMap, HashSet};
use std::fmt::Write as _;
use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::write_text;

const MAX_INPUT_BYTES: usize = 2 * 1024 * 1024;
const UNIT_SEP: char = '\x1F';

/// Drift watchdog classification codes returned in [`TweakDriftEvaluation::status_code`].
pub const DRIFT_STATUS_INCOMPLETE: u8 = 0;
pub const DRIFT_STATUS_NONE_CHECKED: u8 = 1;
pub const DRIFT_STATUS_VERIFIED_CLEAN: u8 = 2;
pub const DRIFT_STATUS_DRIFTED: u8 = 3;

#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct TweakDriftEvaluation {
    pub is_verified_clean: u8,
    pub status_code: u8,
    pub _reserved: [u8; 2],
    pub unverified_total: i32,
}

fn is_ascii_only(text: &str) -> bool {
    text.is_ascii()
}

fn is_blank_ascii(text: &str) -> bool {
    text.bytes().all(|b| b.is_ascii_whitespace())
}

/// Evaluates `TweakPreflightService.FindBatchConflicts` over TSV rows:
/// `id\thive\tregistry_path\tregistry_value_name\n`
///
/// Output rows:
/// - `E\t<index>\n` (empty/blank tweak id)
/// - `D\t<index>\n` (duplicate tweak id)
/// - `R\t<index>\t<first_owner_index>\n` (duplicate physical registry target)
///
/// Returns `None` if any compared identifier/path contains non-ASCII characters
/// (deferring to C# `StringComparer.OrdinalIgnoreCase`).
pub(crate) fn find_batch_conflicts(input: &str) -> Option<String> {
    if !is_ascii_only(input) {
        return None;
    }

    let mut out = String::new();
    let mut seen_ids: HashSet<String> = HashSet::new();
    let mut parsed_rows: Vec<(usize, &str, &str, &str)> = Vec::new();
    let mut has_id_block = false;
    let total_lines = input.split('\n').count();

    for (idx, line) in input.split('\n').enumerate() {
        let line = line.strip_suffix('\r').unwrap_or(line);
        if line.is_empty() && idx + 1 == total_lines && input.ends_with('\n') {
            break;
        }
        let mut parts = line.splitn(4, '\t');
        let id = parts.next().unwrap_or("");
        let hive = parts.next().unwrap_or("");
        let reg_path = parts.next().unwrap_or("");
        let reg_value = parts.next().unwrap_or("");

        if is_blank_ascii(id) {
            let _ = writeln!(out, "E\t{idx}");
            has_id_block = true;
            continue;
        }
        let key = id.to_ascii_lowercase();
        if !seen_ids.insert(key) {
            let _ = writeln!(out, "D\t{idx}");
            has_id_block = true;
        }
        parsed_rows.push((idx, hive, reg_path, reg_value));
    }

    if has_id_block {
        return Some(out);
    }

    let mut reg_targets: HashMap<String, usize> = HashMap::new();
    for (idx, hive, reg_path, reg_value) in parsed_rows {
        if is_blank_ascii(hive) || is_blank_ascii(reg_path) || is_blank_ascii(reg_value) {
            continue;
        }
        let trimmed_path = reg_path.trim_end_matches('\\');
        let target = format!(
            "{}|{}|{}",
            hive.trim(),
            trimmed_path.to_ascii_lowercase(),
            reg_value.to_ascii_lowercase()
        );
        if let Some(&owner_idx) = reg_targets.get(&target) {
            let _ = writeln!(out, "R\t{idx}\t{owner_idx}");
        } else {
            reg_targets.insert(target, idx);
        }
    }

    Some(out)
}

/// Evaluates `TweakPreflightService.FindDependencyBlocks` over TSV rows:
/// `id\tpending(0|1)\trequires_us\tconflicts_us\n`
/// where `requires_us` and `conflicts_us` are `\x1F`-separated tweak IDs.
///
/// Output rows:
/// - `I\t<index>\n` (invalid/blank or duplicate tweak id)
/// - `Q\t<index>\t<required_id>\n` (missing or non-pending required tweak)
/// - `C\t<index>\t<conflict_id>\n` (active conflicting tweak)
pub(crate) fn find_dependency_blocks(input: &str) -> Option<String> {
    if !is_ascii_only(input) {
        return None;
    }
    let mut out = String::new();
    let mut map: HashMap<String, bool> = HashMap::new();
    let mut rows: Vec<DependencyRow<'_>> = Vec::new();
    if collect_dependency_rows(input, &mut out, &mut map, &mut rows) {
        return Some(out);
    }
    report_dependency_blocks(&rows, &map, &mut out);
    Some(out)
}

struct DependencyRow<'a> {
    idx: usize,
    id: &'a str,
    pending: bool,
    requires: &'a str,
    conflicts: &'a str,
}

/// Parses every row and records an `I` answer per unusable id. Answers `true`
/// when at least one row was unusable, because such an answer stops there.
fn collect_dependency_rows<'a>(
    input: &'a str,
    out: &mut String,
    map: &mut HashMap<String, bool>,
    rows: &mut Vec<DependencyRow<'a>>,
) -> bool {
    let total_lines = input.split('\n').count();
    let mut has_id_error = false;
    for (idx, raw) in input.split('\n').enumerate() {
        let line = raw.strip_suffix('\r').unwrap_or(raw);
        if line.is_empty() && idx + 1 == total_lines && input.ends_with('\n') {
            break;
        }
        let row = parse_dependency_row(line, idx);
        let key = row.id.to_ascii_lowercase();
        if is_blank_ascii(row.id) || map.contains_key(&key) {
            let _ = writeln!(out, "I\t{idx}");
            has_id_error = true;
            continue;
        }
        map.insert(key, row.pending);
        rows.push(row);
    }
    has_id_error
}

fn parse_dependency_row(line: &str, idx: usize) -> DependencyRow<'_> {
    let mut parts = line.splitn(4, '\t');
    let id = parts.next().unwrap_or("");
    let pending = parts.next().unwrap_or("0") == "1";
    let requires = parts.next().unwrap_or("");
    let conflicts = parts.next().unwrap_or("");
    DependencyRow {
        idx,
        id,
        pending,
        requires,
        conflicts,
    }
}

/// One `Q` per missing requirement and one `C` per active conflict, both only
/// for tweaks that are themselves pending.
fn report_dependency_blocks(
    rows: &[DependencyRow<'_>],
    map: &HashMap<String, bool>,
    out: &mut String,
) {
    for row in rows {
        if !row.pending {
            continue;
        }
        for required in dependency_ids(row.requires) {
            if !is_pending_tweak(map, required) {
                let _ = writeln!(out, "Q\t{}\t{required}", row.idx);
            }
        }
        for conflict in dependency_ids(row.conflicts) {
            if is_pending_tweak(map, conflict) {
                let _ = writeln!(out, "C\t{}\t{conflict}", row.idx);
            }
        }
    }
}

/// The non-empty tweak ids in one `\x1F`-separated cell.
fn dependency_ids(cell: &str) -> impl Iterator<Item = &str> {
    cell.split(UNIT_SEP).filter(|id| !id.is_empty())
}

fn is_pending_tweak(map: &HashMap<String, bool>, id: &str) -> bool {
    map.get(&id.to_ascii_lowercase()).copied().unwrap_or(false)
}

pub(crate) fn evaluate_drift(
    checked: i32,
    drifted: i32,
    failed: i32,
    unavailable: i32,
) -> Option<TweakDriftEvaluation> {
    if checked < 0 || drifted < 0 || failed < 0 || unavailable < 0 {
        return None;
    }
    let unverified_total = failed.saturating_add(unavailable);
    let is_verified_clean = checked > 0 && failed == 0 && unavailable == 0 && drifted == 0;
    let status_code = if failed > 0 || unavailable > 0 {
        DRIFT_STATUS_INCOMPLETE
    } else if checked == 0 {
        DRIFT_STATUS_NONE_CHECKED
    } else if drifted == 0 {
        DRIFT_STATUS_VERIFIED_CLEAN
    } else {
        DRIFT_STATUS_DRIFTED
    };

    Some(TweakDriftEvaluation {
        is_verified_clean: u8::from(is_verified_clean),
        status_code,
        _reserved: [0; 2],
        unverified_total,
    })
}

unsafe fn read_utf8_input<'a>(ptr: *const u8, len: usize) -> Option<&'a str> {
    if len == 0 {
        return Some("");
    }
    if ptr.is_null() || len > MAX_INPUT_BYTES {
        return None;
    }
    let slice = std::slice::from_raw_parts(ptr, len);
    std::str::from_utf8(slice).ok()
}

/// Evaluates batch ID and registry-target conflicts for `TweakPreflightService.FindBatchConflicts`.
///
/// Two-step UTF-8 buffer ABI: returns `>= 0` bytes written, `-(required)` if buffer is too small
/// or null, or `-1` on invalid input / non-ASCII fallback / panic.
///
/// # Safety
/// `rows_utf8`, when `rows_len > 0`, must be readable for `rows_len` bytes.
/// `out_buf`, when non-null, must be writable for `out_cap` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_tweak_preflight_find_batch_conflicts_utf8(
    rows_utf8: *const u8,
    rows_len: usize,
    out_buf: *mut u8,
    out_cap: usize,
) -> isize {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(input) = read_utf8_input(rows_utf8, rows_len) else {
            return -1;
        };
        let Some(output) = find_batch_conflicts(input) else {
            return -1;
        };
        write_text(&output, out_buf, out_cap)
    }))
    .unwrap_or(-1)
}

/// Evaluates selection-only tweak dependency and conflict blocks for `TweakPreflightService.FindDependencyBlocks`.
///
/// Two-step UTF-8 buffer ABI: returns `>= 0` bytes written, `-(required)` if buffer is too small
/// or null, or `-1` on invalid input / non-ASCII fallback / panic.
///
/// # Safety
/// `rows_utf8`, when `rows_len > 0`, must be readable for `rows_len` bytes.
/// `out_buf`, when non-null, must be writable for `out_cap` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_tweak_preflight_find_dependency_blocks_utf8(
    rows_utf8: *const u8,
    rows_len: usize,
    out_buf: *mut u8,
    out_cap: usize,
) -> isize {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(input) = read_utf8_input(rows_utf8, rows_len) else {
            return -1;
        };
        let Some(output) = find_dependency_blocks(input) else {
            return -1;
        };
        write_text(&output, out_buf, out_cap)
    }))
    .unwrap_or(-1)
}

/// Evaluates `TweakDriftWatchdogService` health and summary classification.
///
/// Returns `1` on success, `-1` on invalid negative counts, null pointer, or panic.
///
/// # Safety
/// `out_eval` must be a valid writable pointer to [`TweakDriftEvaluation`].
#[no_mangle]
pub unsafe extern "C" fn spanky_tweak_drift_evaluate(
    checked: i32,
    drifted: i32,
    failed: i32,
    unavailable: i32,
    out_eval: *mut TweakDriftEvaluation,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if out_eval.is_null() {
            return -1;
        }
        let Some(eval) = evaluate_drift(checked, drifted, failed, unavailable) else {
            return -1;
        };
        *out_eval = eval;
        1
    }))
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn batch_conflicts_detect_empty_duplicate_ids_and_registry_collisions() {
        // Empty and duplicate IDs short-circuit before registry checks.
        let dup_input = "a.one\t1\tSOFTWARE\\Test\tVal\n\t1\tSOFTWARE\\Test\tVal\nA.ONE\t1\tSOFTWARE\\Other\tVal\n";
        let dup_out = find_batch_conflicts(dup_input).expect("ascii");
        assert_eq!(dup_out, "E\t1\nD\t2\n");

        // Distinct IDs colliding on same hive+path(trimmed)+value (case-insensitive).
        let reg_input = "tweak.a\t-2147483646\tSOFTWARE\\Foo\\\tBar\ntweak.b\t-2147483646\tsoftware\\foo\tbar\ntweak.c\t\t\t\n";
        let reg_out = find_batch_conflicts(reg_input).expect("ascii");
        assert_eq!(reg_out, "R\t1\t0\n");

        // Clean batch produces empty string.
        let clean = "tweak.a\t1\tSOFTWARE\\A\tV1\ntweak.b\t1\tSOFTWARE\\B\tV2\n";
        assert_eq!(find_batch_conflicts(clean).as_deref(), Some(""));
    }

    #[test]
    fn dependency_blocks_detect_missing_requires_and_active_conflicts() {
        let rows = format!(
            "tweak.a\t1\ttweak.req{UNIT_SEP}tweak.present\ttweak.conf\n\
             tweak.present\t1\t\t\n\
             tweak.conf\t1\t\t\n\
             tweak.inactive\t0\ttweak.missing\ttweak.present\n"
        );
        let out = find_dependency_blocks(&rows).expect("ascii");
        assert_eq!(out, "Q\t0\ttweak.req\nC\t0\ttweak.conf\n");

        // Duplicate ID short-circuits before dependency traversal.
        let dup = "tweak.a\t1\ttweak.missing\t\nTWEAK.A\t1\t\t\n";
        assert_eq!(find_dependency_blocks(dup).as_deref(), Some("I\t1\n"));
    }

    #[test]
    fn dependency_rows_ignore_blank_cells_and_a_trailing_newline() {
        assert_eq!(dependency_ids("").collect::<Vec<_>>(), Vec::<&str>::new());
        assert_eq!(
            dependency_ids(&format!("a{UNIT_SEP}{UNIT_SEP}b")).collect::<Vec<_>>(),
            vec!["a", "b"]
        );

        let mut map: HashMap<String, bool> = HashMap::new();
        map.insert("tweak.on".to_string(), true);
        map.insert("tweak.off".to_string(), false);
        assert!(is_pending_tweak(&map, "TWEAK.ON"));
        assert!(!is_pending_tweak(&map, "tweak.off"));
        assert!(!is_pending_tweak(&map, "tweak.missing"));

        // The final empty line of a newline-terminated input is not a row.
        let rows = "tweak.a\t1\ttweak.off\t\n";
        assert_eq!(
            find_dependency_blocks(rows).as_deref(),
            Some("Q\t0\ttweak.off\n")
        );
        // A blank id is an `I` row and stops the answer.
        let blank = "tweak.a\t1\ttweak.off\t\n  \t0\t\t\n";
        assert_eq!(find_dependency_blocks(blank).as_deref(), Some("I\t1\n"));
        // CRLF rows are read like LF rows.
        let crlf = "tweak.a\t1\t\ttweak.off\r\ntweak.off\t1\t\t\r\n";
        assert_eq!(
            find_dependency_blocks(crlf).as_deref(),
            Some("C\t0\ttweak.off\n")
        );
    }

    #[test]
    fn drift_evaluation_matches_incomplete_clean_none_and_drifted_smoke_cases() {
        let mut eval = TweakDriftEvaluation {
            is_verified_clean: 0,
            status_code: 0,
            _reserved: [0; 2],
            unverified_total: 0,
        };

        // Incomplete (failed=2)
        assert_eq!(
            unsafe { spanky_tweak_drift_evaluate(1, 0, 2, 0, &mut eval) },
            1
        );
        assert_eq!(eval.is_verified_clean, 0);
        assert_eq!(eval.status_code, DRIFT_STATUS_INCOMPLETE);
        assert_eq!(eval.unverified_total, 2);

        // Unavailable=2, checked=0
        assert_eq!(
            unsafe { spanky_tweak_drift_evaluate(0, 0, 0, 2, &mut eval) },
            1
        );
        assert_eq!(eval.is_verified_clean, 0);
        assert_eq!(eval.status_code, DRIFT_STATUS_INCOMPLETE);
        assert_eq!(eval.unverified_total, 2);

        // Verified clean
        assert_eq!(
            unsafe { spanky_tweak_drift_evaluate(3, 0, 0, 0, &mut eval) },
            1
        );
        assert_eq!(eval.is_verified_clean, 1);
        assert_eq!(eval.status_code, DRIFT_STATUS_VERIFIED_CLEAN);
        assert_eq!(eval.unverified_total, 0);

        // Drifted
        assert_eq!(
            unsafe { spanky_tweak_drift_evaluate(3, 1, 0, 0, &mut eval) },
            1
        );
        assert_eq!(eval.is_verified_clean, 0);
        assert_eq!(eval.status_code, DRIFT_STATUS_DRIFTED);

        // Zero checked
        assert_eq!(
            unsafe { spanky_tweak_drift_evaluate(0, 0, 0, 0, &mut eval) },
            1
        );
        assert_eq!(eval.is_verified_clean, 0);
        assert_eq!(eval.status_code, DRIFT_STATUS_NONE_CHECKED);

        // Invalid negative / null
        assert_eq!(
            unsafe { spanky_tweak_drift_evaluate(-1, 0, 0, 0, &mut eval) },
            -1
        );
        assert_eq!(
            unsafe { spanky_tweak_drift_evaluate(1, 0, 0, 0, std::ptr::null_mut()) },
            -1
        );
    }

    #[test]
    fn ffi_buffer_protocol_reports_required_capacity_and_writes_output() {
        let input = "a\t1\tSW\\X\tV\nb\t1\tSW\\X\\\tV\n";
        let req = unsafe {
            spanky_tweak_preflight_find_batch_conflicts_utf8(
                input.as_ptr(),
                input.len(),
                std::ptr::null_mut(),
                0,
            )
        };
        assert!(req < 0);
        let needed = (-req) as usize;
        let mut buf = vec![0u8; needed];
        let written = unsafe {
            spanky_tweak_preflight_find_batch_conflicts_utf8(
                input.as_ptr(),
                input.len(),
                buf.as_mut_ptr(),
                buf.len(),
            )
        };
        assert!(written > 0);
        assert_eq!(&buf[..written as usize], b"R\t1\t0\n");
    }
}
