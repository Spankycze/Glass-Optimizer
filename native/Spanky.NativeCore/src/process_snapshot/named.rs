//! Named-process id and aggregate answers.

use super::spanky_get_process_snapshot_utf8;
use crate::clean_field;
use crate::process_snapshot::row::process_image_stem;
use crate::process_snapshot::system::visit_system_process_information;
use windows::Win32::System::WindowsProgramming::SYSTEM_PROCESS_INFORMATION;

/// Trims working sets in one native process-table pass, excluding newline-delimited UTF-8 names.
/// Returns 1 when the snapshot was processed (individual inaccessible processes are skipped), else 0.
/// # Safety
/// `protected_names` must point to `name_length` readable bytes.
/// Returns matching process identities as UTF-8 `name\tpid\n` records.
/// A null buffer/zero capacity returns the required size as a negative value.
/// # Safety
/// `names` must point to `name_length` readable UTF-8 bytes; output buffer must be writable.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_named_process_ids_utf8(
    buffer: *mut u8,
    capacity: usize,
    names: *const u8,
    name_length: usize,
) -> isize {
    use std::fmt::Write;

    let Some(wanted) = named_ids_request(buffer, capacity, names, name_length) else {
        return -1;
    };
    let mut output = String::new();
    let mut probe = String::with_capacity(48);
    let Some(()) = visit_system_process_information(|entry| {
        let Some((full_name, pid)) = named_process_entry(entry) else {
            return;
        };
        let name = process_stem(&full_name);
        probe.clear();
        probe.extend(name.chars().flat_map(char::to_lowercase));
        if !wanted.contains(probe.as_str()) {
            return;
        }
        let _ = writeln!(output, "{}\t{}", clean_field(name.to_string()), pid);
    }) else {
        return -1;
    };
    if output.is_empty() {
        output.push('\n');
    }
    emit_named_process_rows(&output, buffer, capacity)
}

/// Validates the argument set and lowers the requested names to one set.
///
/// # Safety
/// `names` must point to `name_length` readable bytes.
pub(super) unsafe fn named_ids_request(
    buffer: *mut u8,
    capacity: usize,
    names: *const u8,
    name_length: usize,
) -> Option<std::collections::HashSet<String>> {
    if !named_ids_arguments_are_readable(buffer, capacity, names, name_length) {
        return None;
    }
    let text = std::str::from_utf8(std::slice::from_raw_parts(names, name_length)).ok()?;
    let wanted: std::collections::HashSet<String> = text
        .split('\n')
        .filter(|name| !name.is_empty())
        .map(str::to_lowercase)
        .collect();
    (!wanted.is_empty()).then_some(wanted)
}

/// A null buffer is a size query only when the caller also brought no capacity.
pub(super) fn named_ids_arguments_are_readable(
    buffer: *mut u8,
    capacity: usize,
    names: *const u8,
    name_length: usize,
) -> bool {
    !(buffer.is_null() && capacity != 0)
        && !names.is_null()
        && name_length != 0
        && name_length <= 1024 * 1024
}

/// The image name and identity of one table entry, or `None` for an entry a
/// caller cannot name.
pub(super) fn named_process_entry(entry: &SYSTEM_PROCESS_INFORMATION) -> Option<(String, u32)> {
    let (units, pid) = entry_units(entry)?;
    Some((String::from_utf16_lossy(units), pid))
}

/// The image-name units and identity of one table entry, or `None` for an entry
/// a caller cannot name.
fn entry_units(entry: &SYSTEM_PROCESS_INFORMATION) -> Option<(&[u16], u32)> {
    let pid = entry.UniqueProcessId.0 as usize;
    if pid == 0 || pid > u32::MAX as usize {
        return None;
    }
    let name_length = (entry.ImageName.Length / 2) as usize;
    if name_length == 0 {
        return None;
    }
    // SAFETY: the query helper validated the UTF-16 buffer for this entry.
    let units = unsafe { std::slice::from_raw_parts(entry.ImageName.Buffer.0, name_length) };
    Some((units, pid as u32))
}

/// The image name without its extension, which is what the callers match.
pub(super) fn process_stem(full_name: &str) -> &str {
    full_name
        .rsplit_once('.')
        .map(|(stem, _)| stem)
        .filter(|stem| !stem.is_empty())
        .unwrap_or(full_name)
}

/// Copies the rows without a terminator: a null buffer reports the exact
/// negative length so the caller can size itself.
///
/// # Safety
/// `buffer` must be null for a size query or point to `capacity` writable bytes.
pub(super) unsafe fn emit_named_process_rows(
    output: &str,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let bytes = output.as_bytes();
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() {
        return if capacity == 0 {
            -(bytes.len() as isize)
        } else {
            -1
        };
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
}

/// Aggregates one process snapshot for a newline-separated, case-insensitive
/// set of executable names. Each output record is
/// `PROCESS_NAME\tCOUNT\tWORKING_SET_BYTES\tCPU_100NS_TICKS`.
/// The process table is sampled once in NativeCore; callers do not need to
/// materialize or open managed process wrappers for the requested names.
///
/// # Safety
/// `names` must point to `name_capacity` readable UTF-8 bytes, and `buffer`
/// must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_named_process_aggregate_utf8(
    buffer: *mut u8,
    capacity: usize,
    names: *const u8,
    name_capacity: usize,
    include_counters: i32,
) -> isize {
    let Some(wanted) = aggregate_request_names(names, name_capacity) else {
        return -1;
    };
    if wanted.is_empty() {
        return 0;
    }
    let mut aggregates = ProcessAggregates::new();
    let collected = if include_counters != 0 {
        aggregate_from_snapshot(&wanted, &mut aggregates)
    } else {
        aggregate_from_process_table(&wanted, &mut aggregates)
    };
    if !collected {
        return -1;
    }
    emit_aggregate_rows(&render_aggregates(&aggregates), buffer, capacity)
}

/// One aggregate row per name: `name`, count, working-set bytes and CPU ticks.
pub(super) type ProcessAggregates = std::collections::HashMap<String, (u64, u64, u64)>;

/// Validates the request and lowers its names to one set.
///
/// # Safety
/// `names` must point to `name_capacity` readable bytes.
pub(super) unsafe fn aggregate_request_names(
    names: *const u8,
    name_capacity: usize,
) -> Option<std::collections::HashSet<String>> {
    if names.is_null() || name_capacity == 0 || name_capacity > 1024 * 1024 {
        return None;
    }
    let text = std::str::from_utf8(std::slice::from_raw_parts(names, name_capacity)).ok()?;
    Some(
        text.split('\n')
            .map(str::trim)
            .filter(|name| !name.is_empty() && !name.contains(['\r', '\t']))
            .map(str::to_ascii_lowercase)
            .collect(),
    )
}

/// One parsed `name`, working-set and CPU column set, or `None` for a row that
/// cannot be aggregated.
pub(super) fn aggregate_row(line: &str) -> Option<(&str, u64, u64)> {
    let mut fields = line.split('\t');
    let name = fields.next()?;
    let _pid = fields.next()?;
    let working_set = fields.next()?.parse::<u64>().ok()?;
    let cpu_ticks = fields.next()?.parse::<u64>().ok()?;
    Some((name, working_set, cpu_ticks))
}

/// Folds one match into the totals.
pub(super) fn add_aggregate(
    aggregates: &mut ProcessAggregates,
    key: String,
    working_set: u64,
    cpu_ticks: u64,
) {
    let entry = aggregates.entry(key).or_insert((0, 0, 0));
    entry.0 = entry.0.saturating_add(1);
    entry.1 = entry.1.saturating_add(working_set);
    entry.2 = entry.2.saturating_add(cpu_ticks);
}

/// Aggregates from a rendered mode-6 snapshot, which carries the counters.
/// Mode 6 is mode 3 without the system-wide thread enumeration. The aggregate
/// reports presence, working set and CPU time only, so the thread column it
/// would have produced was parsed away by every consumer.
fn aggregate_from_snapshot(
    wanted: &std::collections::HashSet<String>,
    aggregates: &mut ProcessAggregates,
) -> bool {
    let Some(snapshot) = render_process_snapshot(6) else {
        return false;
    };
    let Ok(text) = std::str::from_utf8(&snapshot) else {
        return false;
    };
    for line in text.lines() {
        let Some((name, working_set, cpu_ticks)) = aggregate_row(line) else {
            continue;
        };
        let key = name.to_ascii_lowercase();
        if !wanted.contains(&key) {
            continue;
        }
        add_aggregate(aggregates, key, working_set, cpu_ticks);
    }
    true
}

/// Aggregates from the process table itself, which has presence only.
fn aggregate_from_process_table(
    wanted: &std::collections::HashSet<String>,
    aggregates: &mut ProcessAggregates,
) -> bool {
    visit_system_process_information(|entry| {
        let Some(key) = aggregate_table_key(entry) else {
            return;
        };
        if !wanted.contains(&key) {
            return;
        }
        add_aggregate(aggregates, key, 0, 0);
    })
    .is_some()
}

fn aggregate_table_key(entry: &SYSTEM_PROCESS_INFORMATION) -> Option<String> {
    let (units, _) = entry_units(entry)?;
    Some(clean_field(String::from_utf16_lossy(process_image_stem(units))).to_ascii_lowercase())
}

fn render_aggregates(aggregates: &ProcessAggregates) -> String {
    use std::fmt::Write;

    let mut output = String::new();
    for (name, (count, working_set, cpu_ticks)) in aggregates {
        let _ = writeln!(output, "{name}\t{count}\t{working_set}\t{cpu_ticks}");
    }
    output
}

/// Copies the aggregate rows without a terminator: a null buffer reports the
/// exact negative length so the caller can size itself.
///
/// # Safety
/// `buffer` must be null for a size query or point to `capacity` writable bytes.
pub(super) unsafe fn emit_aggregate_rows(output: &str, buffer: *mut u8, capacity: usize) -> isize {
    let bytes = output.as_bytes();
    if buffer.is_null() || capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
}

/// Renders the process table straight into a buffer and remembers the last
/// accepted length. A size query is not a cheap metadata call here: rendering
/// the table is what discovers its length, so the null-buffer pass enumerates
/// every process, thread and working set only to throw the rows away.
pub(crate) fn render_process_snapshot(mode: i32) -> Option<Vec<u8>> {
    const MAX_SNAPSHOT_BYTES: usize = 16 * 1024 * 1024;
    static LAST_SNAPSHOT_BYTES: std::sync::atomic::AtomicUsize =
        std::sync::atomic::AtomicUsize::new(0);
    let mut snapshot_size = LAST_SNAPSHOT_BYTES
        .load(std::sync::atomic::Ordering::Relaxed)
        .clamp(256 * 1024, MAX_SNAPSHOT_BYTES);
    // Processes appear and vanish faster than one enumeration takes, so the
    // guess is routinely smaller than the list the fill pass renders. Retrying
    // at the size the fill pass demanded keeps a busy machine from turning a
    // perfectly readable process list into no verdict.
    for _ in 0..4 {
        let mut candidate = vec![0u8; snapshot_size];
        let written = unsafe {
            spanky_get_process_snapshot_utf8(candidate.as_mut_ptr(), candidate.len(), mode)
        };
        // A zero-length table is no verdict, same as the old size query.
        if written > 0 && written as usize <= candidate.len() {
            candidate.truncate(written as usize);
            LAST_SNAPSHOT_BYTES.store(
                written as usize + 4096,
                std::sync::atomic::Ordering::Relaxed,
            );
            return Some(candidate);
        }
        let Some(needed) = (written < 0 && written != isize::MIN).then_some(written.unsigned_abs())
        else {
            break;
        };
        if needed > MAX_SNAPSHOT_BYTES {
            break;
        }
        snapshot_size = needed;
    }
    None
}
