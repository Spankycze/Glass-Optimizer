use super::*;

#[inline]
pub(super) fn to_ascii_lower(unit: u16) -> u16 {
    if (b'A' as u16..=b'Z' as u16).contains(&unit) {
        unit + 32
    } else {
        unit
    }
}

pub(super) fn equals_ascii_ignore_case(units: &[u16], needle: &str) -> bool {
    units.len() == needle.len()
        && units
            .iter()
            .zip(needle.bytes())
            .all(|(&u, b)| to_ascii_lower(u) == u16::from(b))
}

pub(super) fn starts_with_ascii_ignore_case(units: &[u16], prefix: &str) -> bool {
    units.len() >= prefix.len()
        && units[..prefix.len()]
            .iter()
            .zip(prefix.bytes())
            .all(|(&u, b)| to_ascii_lower(u) == u16::from(b))
}

pub(crate) fn clamp_limit(requested: i32) -> i32 {
    requested.max(1)
}

pub(crate) fn retention_keep_count(total_count: i32, max_batches: i32) -> i32 {
    if total_count <= 0 {
        return 0;
    }
    let cap = if max_batches <= 0 {
        TWEAK_HISTORY_MAX_BATCHES
    } else {
        max_batches
    };
    total_count.min(cap)
}

/// Classifies whether a tweak history item is synthetic/smoke and must be
/// excluded from overview projections and sanitized out of stored history.
///
/// Mirrors:
/// `item.Section.Equals("smoke", OrdinalIgnoreCase) || item.Id.StartsWith("smoke.", OrdinalIgnoreCase)`.
///
/// Returns `None` when non-ASCII units appear in the checked positions so the
/// caller can fall back to CLR `OrdinalIgnoreCase`.
pub(crate) fn is_synthetic_item(section: &[u16], id: &[u16]) -> Option<bool> {
    if section.len() == 5 {
        if !section.iter().all(|&u| u < 0x0080) {
            return None;
        }
        if equals_ascii_ignore_case(section, "smoke") {
            return Some(true);
        }
    }

    if id.len() >= 6 {
        if !id[..6].iter().all(|&u| u < 0x0080) {
            return None;
        }
        if starts_with_ascii_ignore_case(id, "smoke.") {
            return Some(true);
        }
    }

    Some(false)
}

pub(crate) fn effective_state(
    batch_restored: bool,
    item_restored: bool,
    previous: bool,
    applied: bool,
) -> bool {
    if batch_restored || item_restored {
        previous
    } else {
        applied
    }
}

pub(crate) fn summarize_restore_flags(flags: &[u8]) -> Option<TweakBatchRestoreSummary> {
    let item_count = i32::try_from(flags.len()).ok()?;
    let mut restored_count = 0i32;
    let mut failed_count = 0i32;
    for &flag in flags {
        if flag != 0 {
            restored_count = restored_count.checked_add(1)?;
        } else {
            failed_count = failed_count.checked_add(1)?;
        }
    }
    Some(TweakBatchRestoreSummary {
        item_count,
        restored_count,
        failed_count,
        completely_restored: u8::from(failed_count == 0),
        _reserved: [0; 3],
    })
}

pub(crate) fn can_reuse_overview_cache(probe: &OverviewCacheProbe) -> bool {
    probe.has_overview_cache != 0
        && probe.has_list_cache != 0
        && probe.observed_write_utc_ticks == probe.cached_overview_write_utc_ticks
        && probe.observed_write_utc_ticks == probe.cached_list_write_utc_ticks
        && probe.requested_max_recent == probe.cached_max_recent
        && probe.requested_max_batches == probe.cached_max_batches
}

/// Clamps a requested history batch or recent-item limit to at least `1`.
#[no_mangle]
pub extern "C" fn spanky_tweak_history_clamp_limit(requested: i32) -> i32 {
    catch_unwind(|| clamp_limit(requested)).unwrap_or(1)
}

/// Returns how many leading batches to keep after inserting a new batch.
/// When `max_batches <= 0`, defaults to `TWEAK_HISTORY_MAX_BATCHES` (120).
#[no_mangle]
pub extern "C" fn spanky_tweak_history_retention_keep_count(
    total_count: i32,
    max_batches: i32,
) -> i32 {
    catch_unwind(|| retention_keep_count(total_count, max_batches)).unwrap_or(-1)
}
