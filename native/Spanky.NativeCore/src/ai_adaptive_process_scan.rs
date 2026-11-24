use std::panic::catch_unwind;

const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;

fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn interval_seconds(
    workload: i32,
    game_active: u8,
    has_cpu_percent: u8,
    cpu_percent: f64,
    user_actually_away: u8,
) -> Option<i32> {
    let game_active = flag(game_active)?;
    let has_cpu_percent = flag(has_cpu_percent)?;
    let user_actually_away = flag(user_actually_away)?;
    if game_active
        || workload == 0
        || workload == 4
        || !has_cpu_percent
        || !cpu_percent.is_finite()
        || cpu_percent >= 25.0
        || cpu_percent < 0.0
    {
        return Some(2);
    }
    Some(if workload == 3 {
        4
    } else if workload == 1 {
        if user_actually_away {
            15
        } else {
            5
        }
    } else {
        3
    })
}

fn cpu_window_seconds(previous_timestamp: i64, current_timestamp: i64, frequency: i64) -> f64 {
    if previous_timestamp <= 0 || current_timestamp <= previous_timestamp || frequency <= 0 {
        return 0.25;
    }
    ((current_timestamp as f64 - previous_timestamp as f64) / frequency as f64).max(0.25)
}

fn cpu_window_comparable(previous_timestamp: i64, current_timestamp: i64, frequency: i64) -> bool {
    previous_timestamp > 0
        && current_timestamp > previous_timestamp
        && frequency > 0
        && (current_timestamp as f64 - previous_timestamp as f64) / frequency as f64 <= 60.0
}

fn same_foreground(
    before_handle: i64,
    before_process_id: i32,
    after_handle: i64,
    after_process_id: i32,
) -> bool {
    before_handle != 0
        && before_process_id > 0
        && before_handle == after_handle
        && before_process_id == after_process_id
}

fn can_reuse(
    last_sample_ticks: i64,
    now_ticks: i64,
    interval_ticks: i64,
    previous_foreground_pid: i32,
    current_foreground_pid: i32,
    window: Option<(i64, i64)>,
) -> Option<bool> {
    if !(0..=MAX_DATE_TICKS).contains(&last_sample_ticks)
        || !(0..=MAX_DATE_TICKS).contains(&now_ticks)
    {
        return None;
    }
    Some(
        last_sample_ticks != 0
            && now_ticks >= last_sample_ticks
            && (now_ticks as i128 - last_sample_ticks as i128) < interval_ticks as i128
            && previous_foreground_pid > 0
            && current_foreground_pid > 0
            && previous_foreground_pid == current_foreground_pid
            && window.is_none_or(|(previous, current)| {
                previous != 0 && current != 0 && previous == current
            }),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_scan_interval_seconds(
    workload: i32,
    game_active: u8,
    has_cpu_percent: u8,
    cpu_percent: f64,
    user_actually_away: u8,
) -> i32 {
    catch_unwind(|| {
        interval_seconds(
            workload,
            game_active,
            has_cpu_percent,
            cpu_percent,
            user_actually_away,
        )
        .unwrap_or(-1)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_scan_cpu_window_seconds(
    previous_timestamp: i64,
    current_timestamp: i64,
    frequency: i64,
) -> f64 {
    catch_unwind(|| cpu_window_seconds(previous_timestamp, current_timestamp, frequency))
        .unwrap_or(f64::NAN)
}

#[no_mangle]
pub extern "C" fn spanky_ai_scan_cpu_window_comparable(
    previous_timestamp: i64,
    current_timestamp: i64,
    frequency: i64,
) -> i32 {
    catch_unwind(|| {
        i32::from(cpu_window_comparable(
            previous_timestamp,
            current_timestamp,
            frequency,
        ))
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_scan_same_foreground(
    before_handle: i64,
    before_process_id: i32,
    after_handle: i64,
    after_process_id: i32,
) -> i32 {
    catch_unwind(|| {
        i32::from(same_foreground(
            before_handle,
            before_process_id,
            after_handle,
            after_process_id,
        ))
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_scan_can_reuse(
    last_sample_ticks: i64,
    now_ticks: i64,
    interval_ticks: i64,
    previous_foreground_pid: i32,
    current_foreground_pid: i32,
    has_window: u8,
    previous_window_handle: i64,
    current_window_handle: i64,
) -> i32 {
    catch_unwind(|| {
        let Some(has_window) = flag(has_window) else {
            return -1;
        };
        can_reuse(
            last_sample_ticks,
            now_ticks,
            interval_ticks,
            previous_foreground_pid,
            current_foreground_pid,
            has_window.then_some((previous_window_handle, current_window_handle)),
        )
        .map_or(-1, i32::from)
    })
    .unwrap_or(-1)
}
