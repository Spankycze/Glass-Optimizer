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
        if status_updated_ticks != 0 || status_window_handle != 0 || status_process_id != 0 {
            return None;
        }
        return Some(0);
    }
    if !valid_ticks(status_updated_ticks) {
        return None;
    }
    if !cpu_evidence_available
        || captured_ticks > now_ticks
        || now_ticks - captured_ticks > FOUR_SECONDS_TICKS
        || status_updated_ticks > now_ticks
        || now_ticks - status_updated_ticks > FOUR_SECONDS_TICKS
    {
        return Some(0);
    }
    Some(i32::from(
        status_window_handle != 0
            && status_process_id > 0
            && status_window_handle == live_window_handle
            && status_process_id == live_process_id,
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
