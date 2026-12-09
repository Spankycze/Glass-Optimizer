//! Pure eligibility, budget, cadence, telemetry-validation, startup-identity,
//! and journal-stamp rules for `AiThirdPartyIdleAutomationService` (`.cs`,
//! `.Part03.cs`, `.Part06.cs`, `.Part11.cs`) — Wave 11c, ABI `0x000D8F00`.

use std::panic::catch_unwind;

use super::super::*;
use super::text::*;

pub(crate) fn has_journal_stamp_changed(
    known_exists: bool,
    known_length: i64,
    known_write_utc_ticks: i64,
    current_exists: bool,
    current_length: i64,
    current_write_utc_ticks: i64,
) -> Option<bool> {
    if !valid_ticks(known_write_utc_ticks) || !valid_ticks(current_write_utc_ticks) {
        return None;
    }
    Some(
        known_exists != current_exists
            || (current_exists
                && (known_length != current_length
                    || known_write_utc_ticks != current_write_utc_ticks)),
    )
}

pub(crate) fn is_journal_metadata_probe_due(
    last_probe_utc_ticks: i64,
    last_probe_kind: u8,
    now_utc_ticks: i64,
) -> Option<bool> {
    if !valid_ticks(last_probe_utc_ticks) || !valid_ticks(now_utc_ticks) {
        return None;
    }
    let throttled = last_probe_kind == DATE_KIND_UTC
        && now_utc_ticks >= last_probe_utc_ticks
        && ((now_utc_ticks as i128) - (last_probe_utc_ticks as i128)) < 10 * TICKS_PER_SECOND;
    Some(!throttled)
}

/// Evaluates `HasJournalStampChanged`.
#[no_mangle]
pub extern "C" fn spanky_third_party_has_journal_stamp_changed(
    known_exists: u8,
    known_length: i64,
    known_write_utc_ticks: i64,
    current_exists: u8,
    current_length: i64,
    current_write_utc_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        let (Some(k_ex), Some(c_ex)) = (flag(known_exists), flag(current_exists)) else {
            return -1;
        };
        match has_journal_stamp_changed(
            k_ex,
            known_length,
            known_write_utc_ticks,
            c_ex,
            current_length,
            current_write_utc_ticks,
        ) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    })
    .unwrap_or(-1)
}

/// Evaluates `CanReplaceJournalStamp`.
#[no_mangle]
pub extern "C" fn spanky_third_party_can_replace_journal_stamp(
    stamp_known: u8,
    old_exists: u8,
    old_length: i64,
    old_utc_ticks: i64,
    disk_exists: u8,
    disk_length: i64,
    disk_utc_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        let (Some(known), Some(o_ex), Some(d_ex)) =
            (flag(stamp_known), flag(old_exists), flag(disk_exists))
        else {
            return -1;
        };
        if !known {
            return 0;
        }
        match has_journal_stamp_changed(
            o_ex,
            old_length,
            old_utc_ticks,
            d_ex,
            disk_length,
            disk_utc_ticks,
        ) {
            Some(changed) => i32::from(!changed),
            None => -1,
        }
    })
    .unwrap_or(-1)
}

/// Evaluates whether the 10-second journal metadata probe cadence is due.
#[no_mangle]
pub extern "C" fn spanky_third_party_is_journal_metadata_probe_due(
    last_probe_utc_ticks: i64,
    last_probe_kind: u8,
    now_utc_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        match is_journal_metadata_probe_due(last_probe_utc_ticks, last_probe_kind, now_utc_ticks) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    })
    .unwrap_or(-1)
}

/// Evaluates `MissingJournalRequiresFailClosed`.
#[no_mangle]
pub extern "C" fn spanky_third_party_missing_journal_requires_fail_closed(
    stamp_known: u8,
    previous_file_exists: u8,
    active_owners: i32,
    active_references: i32,
) -> i32 {
    catch_unwind(|| {
        let (Some(known), Some(prev)) = (flag(stamp_known), flag(previous_file_exists)) else {
            return -1;
        };
        if active_owners < 0 || active_references < 0 {
            return -1;
        }
        i32::from((known && prev) || active_owners > 0 || active_references > 0)
    })
    .unwrap_or(-1)
}
