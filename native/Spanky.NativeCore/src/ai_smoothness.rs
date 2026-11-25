use std::panic::catch_unwind;

const STATE_UNKNOWN: i32 = 0;
const STATE_MEMORY_PRESSURE: i32 = 1;
const STATE_CPU_PRESSURE: i32 = 2;
const STATE_SINGLE_CORE_PRESSURE: i32 = 3;
const STATE_GAMING: i32 = 4;
const STATE_DISK_PRESSURE: i32 = 5;
const STATE_DISK_LATENCY: i32 = 6;
const STATE_NORMAL: i32 = 7;
const SECOND_TICKS: i64 = 10_000_000;
const SAMPLE_GAP_LIMIT_TICKS: i64 = 75 * SECOND_TICKS;
const QUIET_SAMPLES_REQUIRED: i32 = 3;
const INSUFFICIENT_QUIET_SECONDS: i32 = 90;

fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn valid_disk_latency_pressure(
    game: bool,
    busy_present: bool,
    busy: f64,
    latency_present: bool,
    latency_ms: f64,
) -> bool {
    !game
        && busy_present
        && (5.0..=100.0).contains(&busy)
        && latency_present
        && (50.0..=5000.0).contains(&latency_ms)
        && busy.is_finite()
        && latency_ms.is_finite()
}

#[derive(Clone, Copy)]
struct SmoothnessInput {
    used_ram_percent: f64,
    free_gib: f64,
    cpu: f64,
    game: u8,
    disk_busy_present: u8,
    disk_busy: f64,
    sustained_disk_busy_samples: i32,
    disk_latency_present: u8,
    disk_latency_ms: f64,
    sustained_disk_latency_samples: i32,
    sustained_logical_core_samples: i32,
}

fn evaluate(input: SmoothnessInput) -> Option<i32> {
    let game = flag(input.game)?;
    let disk_busy_present = flag(input.disk_busy_present)?;
    let disk_latency_present = flag(input.disk_latency_present)?;

    if !input.used_ram_percent.is_finite()
        || !input.free_gib.is_finite()
        || !input.cpu.is_finite()
        || input.used_ram_percent < 0.0
        || input.used_ram_percent > 100.0
        || input.free_gib < 0.0
        || input.cpu < 0.0
        || input.cpu > 100.0
    {
        return Some(STATE_UNKNOWN);
    }
    if input.free_gib < 1.5 || (input.used_ram_percent >= 92.0 && input.free_gib < 4.0) {
        return Some(STATE_MEMORY_PRESSURE);
    }
    if input.cpu >= 75.0 {
        return Some(STATE_CPU_PRESSURE);
    }
    if input.sustained_logical_core_samples >= 3 {
        return Some(STATE_SINGLE_CORE_PRESSURE);
    }
    if game {
        return Some(STATE_GAMING);
    }
    if disk_busy_present
        && (80.0..=100.0).contains(&input.disk_busy)
        && input.sustained_disk_busy_samples >= 3
    {
        return Some(STATE_DISK_PRESSURE);
    }
    if valid_disk_latency_pressure(
        game,
        disk_busy_present,
        input.disk_busy,
        disk_latency_present,
        input.disk_latency_ms,
    ) && input.sustained_disk_latency_samples >= 3
    {
        return Some(STATE_DISK_LATENCY);
    }
    Some(STATE_NORMAL)
}

fn sample_gap_reset_required(gap_ticks: i64) -> bool {
    !(0..=SAMPLE_GAP_LIMIT_TICKS).contains(&gap_ticks)
}

fn recovery_allows_experiment(
    quiet_samples: i32,
    last_pressure_ticks: i64,
    now_ticks: i64,
    cooldown_ticks: i64,
) -> Option<bool> {
    if quiet_samples < QUIET_SAMPLES_REQUIRED || now_ticks < last_pressure_ticks {
        return Some(false);
    }
    if last_pressure_ticks == 0 {
        return Some(true);
    }
    let elapsed_ticks = now_ticks.checked_sub(last_pressure_ticks)?;
    Some(elapsed_ticks >= cooldown_ticks)
}

fn recovery_remaining_seconds(
    quiet_samples: i32,
    last_pressure_ticks: i64,
    now_ticks: i64,
    cooldown_ticks: i64,
) -> Option<i32> {
    if quiet_samples < QUIET_SAMPLES_REQUIRED {
        return Some(INSUFFICIENT_QUIET_SECONDS);
    }
    if last_pressure_ticks == 0 {
        return Some(0);
    }
    let elapsed_ticks = now_ticks.checked_sub(last_pressure_ticks)?;
    let remaining_ticks = cooldown_ticks.checked_sub(elapsed_ticks)?;
    let seconds = (remaining_ticks as f64 / SECOND_TICKS as f64).ceil();
    if !seconds.is_finite() || seconds <= 0.0 {
        return Some(0);
    }
    if seconds >= i32::MAX as f64 {
        return Some(i32::MAX);
    }
    Some(seconds as i32)
}

#[no_mangle]
pub extern "C" fn spanky_ai_smoothness_evaluate(
    used_ram_percent: f64,
    free_gib: f64,
    cpu: f64,
    game: u8,
    disk_busy_present: u8,
    disk_busy: f64,
    sustained_disk_busy_samples: i32,
    disk_latency_present: u8,
    disk_latency_ms: f64,
    sustained_disk_latency_samples: i32,
    sustained_logical_core_samples: i32,
) -> i32 {
    catch_unwind(|| {
        evaluate(SmoothnessInput {
            used_ram_percent,
            free_gib,
            cpu,
            game,
            disk_busy_present,
            disk_busy,
            sustained_disk_busy_samples,
            disk_latency_present,
            disk_latency_ms,
            sustained_disk_latency_samples,
            sustained_logical_core_samples,
        })
        .unwrap_or(-1)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_smoothness_disk_latency_pressure(
    game: u8,
    busy_present: u8,
    busy: f64,
    latency_present: u8,
    latency_ms: f64,
) -> i32 {
    catch_unwind(|| {
        let game = flag(game)?;
        let busy_present = flag(busy_present)?;
        let latency_present = flag(latency_present)?;
        Some(i32::from(valid_disk_latency_pressure(
            game,
            busy_present,
            busy,
            latency_present,
            latency_ms,
        )))
    })
    .unwrap_or(None)
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_smoothness_sample_gap_reset_required(gap_ticks: i64) -> i32 {
    catch_unwind(|| i32::from(sample_gap_reset_required(gap_ticks))).unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_smoothness_recovery_allows_experiment(
    quiet_samples: i32,
    last_pressure_ticks: i64,
    now_ticks: i64,
    cooldown_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        recovery_allows_experiment(
            quiet_samples,
            last_pressure_ticks,
            now_ticks,
            cooldown_ticks,
        )
        .map_or(-1, i32::from)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_smoothness_recovery_remaining_seconds(
    quiet_samples: i32,
    last_pressure_ticks: i64,
    now_ticks: i64,
    cooldown_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        recovery_remaining_seconds(
            quiet_samples,
            last_pressure_ticks,
            now_ticks,
            cooldown_ticks,
        )
        .unwrap_or(-1)
    })
    .unwrap_or(-1)
}
