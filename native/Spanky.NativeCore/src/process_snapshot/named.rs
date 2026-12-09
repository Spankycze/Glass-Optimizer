use crate::clean_field;

use super::process_image_stem;
use super::system::visit_system_process_information;
use super::write::render_process_snapshot;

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
    if (buffer.is_null() && capacity != 0)
        || names.is_null()
        || name_length == 0
        || name_length > 1024 * 1024
    {
        return -1;
    }
    let Ok(names) = std::str::from_utf8(std::slice::from_raw_parts(names, name_length)) else {
        return -1;
    };
    let wanted: std::collections::HashSet<String> = names
        .split('\n')
        .filter(|name| !name.is_empty())
        .map(str::to_lowercase)
        .collect();
    if wanted.is_empty() {
        return -1;
    }
    let mut output = String::new();
    let mut probe = String::with_capacity(48);
    let Some(()) = visit_system_process_information(|entry| {
        let pid = entry.UniqueProcessId.0 as usize;
        if pid == 0 || pid > u32::MAX as usize {
            return;
        }
        let name_length = (entry.ImageName.Length / 2) as usize;
        if name_length == 0 {
            return;
        }
        // SAFETY: the query helper validated the UTF-16 buffer for this entry.
        let units = unsafe { std::slice::from_raw_parts(entry.ImageName.Buffer.0, name_length) };
        let full_name = String::from_utf16_lossy(units);
        let name = full_name
            .rsplit_once('.')
            .map(|(stem, _)| stem)
            .filter(|stem| !stem.is_empty())
            .unwrap_or(&full_name);
        probe.clear();
        probe.extend(name.chars().flat_map(char::to_lowercase));
        if wanted.contains(probe.as_str()) {
            let _ = writeln!(output, "{}\t{}", clean_field(name.to_string()), pid as u32);
        }
    }) else {
        return -1;
    };
    if output.is_empty() {
        output.push('\n');
    }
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
    use std::collections::{HashMap, HashSet};
    use std::fmt::Write;
    use std::str;

    if names.is_null() || name_capacity == 0 || name_capacity > 1024 * 1024 {
        return -1;
    }
    let Ok(name_bytes) = str::from_utf8(std::slice::from_raw_parts(names, name_capacity)) else {
        return -1;
    };
    let wanted: HashSet<String> = name_bytes
        .split('\n')
        .map(str::trim)
        .filter(|name| !name.is_empty() && !name.contains(['\r', '\t']))
        .map(str::to_ascii_lowercase)
        .collect();
    if wanted.is_empty() {
        return 0;
    }

    let mut aggregates: HashMap<String, (u64, u64, u64)> = HashMap::new();
    if include_counters != 0 {
        // Mode 6 is mode 3 without the system-wide thread enumeration. The
        // aggregate reports presence, working set and CPU time only, so the thread
        // column it would have produced was parsed away by every consumer.
        let Some(snapshot) = render_process_snapshot(6) else {
            return -1;
        };
        let Ok(text) = str::from_utf8(&snapshot) else {
            return -1;
        };
        for line in text.lines() {
            let mut fields = line.split('\t');
            let Some(name) = fields.next() else { continue };
            let Some(_pid) = fields.next() else { continue };
            let Some(working_set) = fields.next().and_then(|value| value.parse::<u64>().ok())
            else {
                continue;
            };
            let Some(cpu_ticks) = fields.next().and_then(|value| value.parse::<u64>().ok()) else {
                continue;
            };
            let key = name.to_ascii_lowercase();
            if !wanted.contains(&key) {
                continue;
            }
            let entry = aggregates.entry(key).or_insert((0, 0, 0));
            entry.0 = entry.0.saturating_add(1);
            entry.1 = entry.1.saturating_add(working_set);
            entry.2 = entry.2.saturating_add(cpu_ticks);
        }
    } else {
        let Some(()) = visit_system_process_information(|entry| {
            let pid = entry.UniqueProcessId.0 as usize;
            if pid == 0 || pid > u32::MAX as usize {
                return;
            }
            let name_length = (entry.ImageName.Length / 2) as usize;
            if name_length == 0 {
                return;
            }
            // SAFETY: the query helper validated the UTF-16 buffer for this entry.
            let units =
                unsafe { std::slice::from_raw_parts(entry.ImageName.Buffer.0, name_length) };
            let name = clean_field(String::from_utf16_lossy(process_image_stem(units)));
            let key = name.to_ascii_lowercase();
            if wanted.contains(&key) {
                let entry = aggregates.entry(key).or_insert((0, 0, 0));
                entry.0 = entry.0.saturating_add(1);
            }
        }) else {
            return -1;
        };
    }

    let mut output = String::new();
    for (name, (count, working_set, cpu_ticks)) in aggregates {
        let _ = writeln!(output, "{name}\t{count}\t{working_set}\t{cpu_ticks}");
    }
    let bytes = output.as_bytes();
    if buffer.is_null() {
        return -(bytes.len() as isize);
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
}
