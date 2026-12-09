//! Delta baseline refresh policy, snapshot decoding and delta comparison.

use std::collections::{HashMap, HashSet};

use super::rules::DELTA_BASELINE_REFRESH_TICKS;

#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct StartupDeltaNative {
    pub added: i32,
    pub removed: i32,
    pub changed: i32,
}

pub(super) fn should_persist_delta_baseline(
    committed_present: bool,
    committed_count: i32,
    current_count: i32,
    committed_utc_ticks: i64,
    now_utc_ticks: i64,
    sequence_equal: bool,
) -> bool {
    !committed_present
        || committed_count != current_count
        || committed_utc_ticks == 0
        || now_utc_ticks <= committed_utc_ticks
        || now_utc_ticks.saturating_sub(committed_utc_ticks) >= DELTA_BASELINE_REFRESH_TICKS
        || !sequence_equal
}

struct DecodedDeltaRow<'a> {
    enabled: bool,
    id: &'a str,
    command: &'a str,
    file_path: Option<&'a str>,
}

fn read_u32_le(buf: &[u8], cursor: &mut usize) -> Option<u32> {
    let end = cursor.checked_add(4)?;
    let bytes: [u8; 4] = buf.get(*cursor..end)?.try_into().ok()?;
    *cursor = end;
    Some(u32::from_le_bytes(bytes))
}

fn read_utf8_len_prefixed<'a>(buf: &'a [u8], cursor: &mut usize) -> Option<&'a str> {
    let len = read_u32_le(buf, cursor)? as usize;
    let end = cursor.checked_add(len)?;
    let slice = buf.get(*cursor..end)?;
    *cursor = end;
    std::str::from_utf8(slice).ok()
}

fn read_opt_utf8_len_prefixed<'a>(buf: &'a [u8], cursor: &mut usize) -> Option<Option<&'a str>> {
    let raw_len = read_u32_le(buf, cursor)?;
    if raw_len == u32::MAX {
        return Some(None);
    }
    let len = raw_len as usize;
    let end = cursor.checked_add(len)?;
    let slice = buf.get(*cursor..end)?;
    *cursor = end;
    Some(Some(std::str::from_utf8(slice).ok()?))
}

fn decode_delta_rows(buf: &[u8]) -> Option<Vec<DecodedDeltaRow<'_>>> {
    if buf.is_empty() {
        return Some(Vec::new());
    }
    let mut cursor = 0usize;
    let count = read_u32_le(buf, &mut cursor)? as usize;
    if count > 100_000 {
        return None;
    }
    let mut rows = Vec::with_capacity(count.min(1024));
    for _ in 0..count {
        let enabled_byte = *buf.get(cursor)?;
        if enabled_byte > 1 {
            return None;
        }
        cursor += 1;
        let id = read_utf8_len_prefixed(buf, &mut cursor)?;
        let command = read_utf8_len_prefixed(buf, &mut cursor)?;
        let file_path = read_opt_utf8_len_prefixed(buf, &mut cursor)?;
        // Abstain on non-ASCII IDs or file paths so C# StringComparer.OrdinalIgnoreCase
        // remains the single authority for Unicode case folding.
        if !id.is_ascii() || file_path.is_some_and(|p| !p.is_ascii()) {
            return None;
        }
        rows.push(DecodedDeltaRow {
            enabled: enabled_byte != 0,
            id,
            command,
            file_path,
        });
    }
    if cursor != buf.len() {
        return None;
    }
    Some(rows)
}

pub(super) fn compute_delta(prev_buf: &[u8], curr_buf: &[u8]) -> Option<StartupDeltaNative> {
    let prev = decode_delta_rows(prev_buf)?;
    let curr = decode_delta_rows(curr_buf)?;

    let mut old_map: HashMap<String, (bool, &str, Option<&str>)> =
        HashMap::with_capacity(prev.len());
    for item in prev {
        let key = item.id.to_ascii_lowercase();
        old_map
            .entry(key)
            .or_insert((item.enabled, item.command, item.file_path));
    }

    let mut seen_current: HashSet<String> = HashSet::with_capacity(curr.len());
    let mut added: i32 = 0;
    let mut changed: i32 = 0;

    for item in curr {
        let key = item.id.to_ascii_lowercase();
        if !seen_current.insert(key.clone()) {
            continue;
        }
        match old_map.remove(&key) {
            None => {
                added = added.saturating_add(1);
            }
            Some((old_enabled, old_cmd, old_path)) => {
                let path_changed = match (old_path, item.file_path) {
                    (None, None) => false,
                    (Some(a), Some(b)) => !a.eq_ignore_ascii_case(b),
                    _ => true,
                };
                if old_cmd != item.command || old_enabled != item.enabled || path_changed {
                    changed = changed.saturating_add(1);
                }
            }
        }
    }

    let removed = i32::try_from(old_map.len()).ok()?;
    Some(StartupDeltaNative {
        added,
        removed,
        changed,
    })
}
