use std::panic::catch_unwind;

const MAX_DATE_TIME_TICKS: i64 = 3_155_378_975_999_999_999;
const FOUR_SECONDS_TICKS: i64 = 40_000_000;

fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn valid_ticks(value: i64) -> bool {
    (0..=MAX_DATE_TIME_TICKS).contains(&value)
}

/// Whether a timestamp reaches into the accepted four-second window.
fn is_fresh(ticks: i64, now_ticks: i64) -> bool {
    ticks <= now_ticks && now_ticks - ticks <= FOUR_SECONDS_TICKS
}

/// A status that is not present must be entirely zeroed, or the evidence is
/// inconsistent and no verdict is possible.
fn absent_status_answer(
    status_updated_ticks: i64,
    status_window_handle: i64,
    status_process_id: i32,
) -> Option<i32> {
    if status_updated_ticks != 0 || status_window_handle != 0 || status_process_id != 0 {
        return None;
    }
    Some(0)
}

/// Only a captured CPU sample and a status both inside the window carry weight.
fn evidence_is_fresh(
    cpu_evidence_available: bool,
    captured_ticks: i64,
    status_updated_ticks: i64,
    now_ticks: i64,
) -> bool {
    cpu_evidence_available
        && is_fresh(captured_ticks, now_ticks)
        && is_fresh(status_updated_ticks, now_ticks)
}

/// One when the status names the live window and process, zero otherwise.
fn identity_matches(
    status_window_handle: i64,
    status_process_id: i32,
    live_window_handle: i64,
    live_process_id: i32,
) -> i32 {
    i32::from(
        status_window_handle != 0
            && status_process_id > 0
            && status_window_handle == live_window_handle
            && status_process_id == live_process_id,
    )
}

#[allow(clippy::too_many_arguments)]
fn fan_ai_tick_evidence(
    captured_ticks: i64,
    status_updated_ticks: i64,
    now_ticks: i64,
    status_present: u8,
    cpu_evidence_available: u8,
    status_window_handle: i64,
    status_process_id: i32,
    live_window_handle: i64,
    live_process_id: i32,
) -> Option<i32> {
    let status_present = flag(status_present)?;
    let cpu_evidence_available = flag(cpu_evidence_available)?;
    if !valid_ticks(captured_ticks) || !valid_ticks(now_ticks) {
        return None;
    }
    if !status_present {
        return absent_status_answer(
            status_updated_ticks,
            status_window_handle,
            status_process_id,
        );
    }
    if !valid_ticks(status_updated_ticks) {
        return None;
    }
    let fresh = evidence_is_fresh(
        cpu_evidence_available,
        captured_ticks,
        status_updated_ticks,
        now_ticks,
    );
    if !fresh {
        return Some(0);
    }
    Some(identity_matches(
        status_window_handle,
        status_process_id,
        live_window_handle,
        live_process_id,
    ))
}

#[no_mangle]
pub extern "C" fn spanky_fan_ai_tick_evidence(
    captured_ticks: i64,
    status_updated_ticks: i64,
    now_ticks: i64,
    status_present: u8,
    cpu_evidence_available: u8,
    status_window_handle: i64,
    status_process_id: i32,
    live_window_handle: i64,
    live_process_id: i32,
) -> i32 {
    catch_unwind(|| {
        fan_ai_tick_evidence(
            captured_ticks,
            status_updated_ticks,
            now_ticks,
            status_present,
            cpu_evidence_available,
            status_window_handle,
            status_process_id,
            live_window_handle,
            live_process_id,
        )
    })
    .ok()
    .flatten()
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    const NOW: i64 = 1_000_000_000;

    fn evidence(
        captured: i64,
        status_updated: i64,
        present: u8,
        cpu_available: u8,
        handle: i64,
        pid: i32,
    ) -> Option<i32> {
        fan_ai_tick_evidence(
            captured,
            status_updated,
            NOW,
            present,
            cpu_available,
            handle,
            pid,
            handle,
            pid,
        )
    }

    #[test]
    fn an_unknown_flag_is_no_verdict() {
        assert_eq!(evidence(NOW, NOW, 2, 1, 7, 42), None);
        assert_eq!(evidence(NOW, NOW, 1, 9, 7, 42), None);
    }

    #[test]
    fn a_capture_outside_the_tick_range_is_no_verdict() {
        assert_eq!(evidence(-1, NOW, 1, 1, 7, 42), None);
        assert_eq!(evidence(NOW, NOW + MAX_DATE_TIME_TICKS, 1, 1, 7, 42), None);
    }

    #[test]
    fn an_absent_status_must_be_zeroed() {
        assert_eq!(evidence(NOW, 0, 0, 1, 0, 0), Some(0));
        assert_eq!(evidence(NOW, 0, 0, 1, 7, 0), None);
        assert_eq!(evidence(NOW, 5, 0, 1, 0, 0), None);
    }

    #[test]
    fn a_status_timestamp_outside_the_tick_range_is_no_verdict() {
        assert_eq!(evidence(NOW, -5, 1, 1, 7, 42), None);
    }

    #[test]
    fn stale_or_missing_cpu_evidence_answers_zero() {
        assert_eq!(evidence(NOW, NOW, 1, 0, 7, 42), Some(0));
        assert_eq!(evidence(NOW + 1, NOW, 1, 1, 7, 42), Some(0));
        assert_eq!(
            evidence(NOW - FOUR_SECONDS_TICKS - 1, NOW, 1, 1, 7, 42),
            Some(0)
        );
        assert_eq!(evidence(NOW, NOW + 1, 1, 1, 7, 42), Some(0));
        assert_eq!(
            evidence(NOW, NOW - FOUR_SECONDS_TICKS - 1, 1, 1, 7, 42),
            Some(0)
        );
    }

    #[test]
    fn fresh_evidence_answers_the_identity_comparison() {
        assert_eq!(evidence(NOW, NOW, 1, 1, 7, 42), Some(1));
        assert_eq!(
            evidence(
                NOW - FOUR_SECONDS_TICKS,
                NOW - FOUR_SECONDS_TICKS,
                1,
                1,
                7,
                42
            ),
            Some(1)
        );
        assert_eq!(
            fan_ai_tick_evidence(NOW, NOW, NOW, 1, 1, 8, 42, 7, 42),
            Some(0)
        );
        assert_eq!(
            fan_ai_tick_evidence(NOW, NOW, NOW, 1, 1, 7, 43, 7, 42),
            Some(0)
        );
        assert_eq!(evidence(NOW, NOW, 1, 1, 0, 42), Some(0));
        assert_eq!(evidence(NOW, NOW, 1, 1, 7, 0), Some(0));
    }

    #[test]
    fn the_export_answers_minus_one_for_an_unknown_flag() {
        assert_eq!(
            spanky_fan_ai_tick_evidence(NOW, NOW, NOW, 2, 1, 7, 42, 7, 42),
            -1
        );
        assert_eq!(
            spanky_fan_ai_tick_evidence(NOW, NOW, NOW, 1, 1, 7, 42, 7, 42),
            1
        );
    }
}
