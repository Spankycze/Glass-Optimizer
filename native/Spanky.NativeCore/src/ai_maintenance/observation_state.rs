use super::evidence::{read_ev, AiItemEvidence};
use super::policy::has_recent_demand;
use super::*;

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_has_recent_demand(
    evidence: *const AiItemEvidence,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    match read_ev(evidence) {
        Some(ev) => i32::from(has_recent_demand(&ev, now_ticks, now_kind)),
        None => -1,
    }
}

/// 0 success (out_present 0/1), -1 invalid arguments.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_last_confirmed_use(
    prior_present: u8,
    prior_ticks: i64,
    prior_kind: u8,
    current_usage: i32,
    now_ticks: i64,
    now_kind: u8,
    out_present: *mut u8,
    out_ticks: *mut i64,
    out_kind: *mut u8,
) -> i32 {
    if out_present.is_null()
        || out_ticks.is_null()
        || out_kind.is_null()
        || !(0..=2).contains(&current_usage)
    {
        return -1;
    }
    let emit = |present: bool, ticks: i64, kind: u8| {
        *out_present = u8::from(present);
        *out_ticks = ticks;
        *out_kind = kind;
        0
    };
    if now_kind != KIND_UTC {
        return emit(prior_present != 0, prior_ticks, prior_kind);
    }
    if current_usage == USAGE_IN_USE {
        return emit(true, now_ticks, now_kind);
    }
    if prior_present == 0 {
        return emit(false, 0, KIND_NULL);
    }
    if prior_kind != KIND_UTC || prior_ticks > now_ticks {
        return emit(true, prior_ticks, prior_kind);
    }
    if now_ticks - prior_ticks <= RECENT_USE_WINDOW {
        emit(true, prior_ticks, prior_kind)
    } else {
        emit(false, 0, KIND_NULL)
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_effective_usage(
    current_usage: i32,
    last_present: u8,
    last_ticks: i64,
    last_kind: u8,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    let mut present = 0u8;
    let mut ticks = 0i64;
    let mut kind = KIND_NULL;
    if spanky_ai_last_confirmed_use(
        last_present,
        last_ticks,
        last_kind,
        current_usage,
        now_ticks,
        now_kind,
        &mut present,
        &mut ticks,
        &mut kind,
    ) != 0
    {
        return -1;
    }
    if present != 0 {
        USAGE_IN_USE
    } else {
        current_usage
    }
}

#[allow(clippy::too_many_arguments)]
fn observation_activated(
    prev_present: u8,
    first_ticks: i64,
    first_kind: u8,
    last_ticks: i64,
    last_kind: u8,
    samples: i32,
    was_running: u8,
    running: u8,
    now_ticks: i64,
    now_kind: u8,
) -> bool {
    running != 0
        && now_kind == KIND_UTC
        && prev_present != 0
        && was_running == 0
        && samples >= 1
        && first_kind == KIND_UTC
        && last_kind == KIND_UTC
        && first_ticks <= last_ticks
        && last_ticks <= now_ticks
        && now_ticks - last_ticks <= OBS_MAX_GAP
}

#[no_mangle]
pub extern "C" fn spanky_ai_observation_was_recently_started(
    prev_present: u8,
    first_ticks: i64,
    first_kind: u8,
    last_ticks: i64,
    last_kind: u8,
    samples: i32,
    was_running: u8,
    live_status: i32,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    // ServiceControllerStatus.Running = 4, StartPending = 2.
    let live = live_status == 4 || live_status == 2;
    i32::from(
        live && observation_activated(
            prev_present,
            first_ticks,
            first_kind,
            last_ticks,
            last_kind,
            samples,
            was_running,
            1,
            now_ticks,
            now_kind,
        ),
    )
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_observation_next(
    prev_present: u8,
    first_ticks: i64,
    first_kind: u8,
    last_ticks: i64,
    last_kind: u8,
    samples: i32,
    was_running: u8,
    now_ticks: i64,
    now_kind: u8,
    running: u8,
    out_first_ticks: *mut i64,
    out_first_kind: *mut u8,
    out_last_ticks: *mut i64,
    out_last_kind: *mut u8,
    out_samples: *mut i32,
    out_was_running: *mut u8,
) -> i32 {
    if out_first_ticks.is_null()
        || out_first_kind.is_null()
        || out_last_ticks.is_null()
        || out_last_kind.is_null()
        || out_samples.is_null()
        || out_was_running.is_null()
    {
        return -1;
    }
    let valid_prev = prev_present != 0
        && first_kind == KIND_UTC
        && last_kind == KIND_UTC
        && samples >= 1
        && first_ticks <= last_ticks
        && last_ticks <= now_ticks
        && now_ticks - last_ticks <= OBS_MAX_GAP
        && (was_running != 0) == (running != 0);
    if now_kind != KIND_UTC || !valid_prev {
        *out_first_ticks = now_ticks;
        *out_first_kind = now_kind;
        *out_last_ticks = now_ticks;
        *out_last_kind = now_kind;
        *out_samples = 1;
        *out_was_running = running;
        return 0;
    }
    if now_ticks - last_ticks < OBS_SAMPLE_INTERVAL {
        *out_first_ticks = first_ticks;
        *out_first_kind = first_kind;
        *out_last_ticks = last_ticks;
        *out_last_kind = last_kind;
        *out_samples = samples;
        *out_was_running = was_running;
        return 0;
    }
    *out_first_ticks = first_ticks;
    *out_first_kind = first_kind;
    *out_last_ticks = now_ticks;
    *out_last_kind = now_kind;
    *out_samples = samples.wrapping_add(1).min(1_000_000);
    *out_was_running = running;
    0
}

#[no_mangle]
pub extern "C" fn spanky_ai_has_long_stopped_observation(
    first_ticks: i64,
    first_kind: u8,
    last_ticks: i64,
    last_kind: u8,
    samples: i32,
    was_running: u8,
    now_ticks: i64,
) -> i32 {
    let long = was_running == 0
        && samples >= 6
        && first_kind == KIND_UTC
        && last_kind == KIND_UTC
        && first_ticks <= last_ticks
        && last_ticks <= now_ticks
        && now_ticks - last_ticks <= OBS_MAX_GAP
        && last_ticks - first_ticks >= OBS_LONG_WINDOW;
    i32::from(long)
}

#[no_mangle]
pub extern "C" fn spanky_ai_probe_due(
    last_present: u8,
    last_ticks: i64,
    last_kind: u8,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    if now_kind != KIND_UTC {
        return 0;
    }
    if last_present == 0 || last_kind != KIND_UTC || last_ticks > now_ticks {
        return 1;
    }
    i32::from(now_ticks - last_ticks >= PROBE_MIN_INTERVAL)
}

#[no_mangle]
pub extern "C" fn spanky_ai_probe_must_refresh(
    device_probe_due: u8,
    prev_present: u8,
    prev_first_ticks: i64,
    prev_last_ticks: i64,
    prev_samples: i32,
    prev_was_running: u8,
    next_first_ticks: i64,
    next_last_ticks: i64,
    next_samples: i32,
    next_was_running: u8,
) -> i32 {
    if device_probe_due != 0 {
        return 1;
    }
    if prev_present == 0 {
        return 1;
    }
    // Record-struct equality compares DateTime ticks only (Kind is ignored).
    let different = prev_first_ticks != next_first_ticks
        || prev_last_ticks != next_last_ticks
        || prev_samples != next_samples
        || (prev_was_running != 0) != (next_was_running != 0);
    i32::from(different)
}
