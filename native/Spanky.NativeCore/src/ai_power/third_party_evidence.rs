//! Third-party A/B/A evidence gates: sampling, comparison and restore decisions.

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_needs_startup(
    can_introduce: u8,
    owns_startup: u8,
    trusted: u8,
) -> i32 {
    i32::from(owns_startup != 0 || (can_introduce != 0 && trusted != 0))
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_skip_unowned(
    enabled: u8,
    can_introduce: u8,
    trusted: u8,
    owned_count: i32,
    reference_count: i32,
) -> i32 {
    i32::from(
        enabled != 0
            && owned_count == 0
            && reference_count == 0
            && (can_introduce == 0 || trusted == 0),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_restore_service(
    originally_running: u8,
    live_status: i32,
    live_mode: i32,
    recorded_mode_present: u8,
    recorded_mode: i32,
) -> i32 {
    i32::from(
        originally_running != 0
            && live_status == 1 // ServiceControllerStatus.Stopped
            && matches!(live_mode, 2 | 3)
            && (recorded_mode_present == 0 || recorded_mode == live_mode),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_restore_cooling_down(
    enabled: u8,
    owned_count: i32,
    previous: i64,
    previous_kind: u8,
    now: i64,
) -> i32 {
    i32::from(
        enabled == 0
            && owned_count > 0
            && previous_kind == 1
            && previous <= now
            && now as i128 - (previous as i128) < 300_000_000,
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_introduce(
    enabled: u8,
    quiet: u8,
    game: u8,
    managed_count: i32,
    measuring_service: u8,
    pending_reference: u8,
) -> i32 {
    i32::from(
        enabled != 0
            && quiet != 0
            && game == 0
            && managed_count < 3
            && measuring_service == 0
            && pending_reference == 0,
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_presence_restore(known: u8, running: u8) -> i32 {
    i32::from(known == 0 || running != 0)
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_retry_journal(
    previous: i64,
    previous_kind: u8,
    now: i64,
) -> i32 {
    i32::from(
        previous == 0
            || previous_kind != 1
            || now < previous
            || now as i128 - previous as i128 >= 600_000_000,
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_sample_stopped(present: u8, status: i32) -> i32 {
    i32::from(present != 0 && status == 1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_reduce(
    absent: i64,
    preference: i32,
    running: u8,
    game: u8,
    quiet: u8,
) -> i32 {
    // Unknown=0, Keep=1, Unused=2; other enum values follow Unknown as before.
    i32::from(
        running == 0
            && game == 0
            && quiet != 0
            && preference != 1
            && absent
                >= if preference == 2 {
                    12_000_000_000
                } else {
                    36_000_000_000
                },
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_accept_sample(
    applied: i64,
    last_sample: i64,
    telemetry: i64,
    telemetry_kind: u8,
    now: i64,
    now_kind: u8,
) -> i32 {
    // IsFresh(telemetry, now, 65 seconds); applied/lastSample Kind is not checked.
    i32::from(
        telemetry_kind == 1
            && now_kind == 1
            && telemetry != 0
            && now >= telemetry
            && now as i128 - telemetry as i128 <= 650_000_000
            && now as i128 - applied as i128 >= 1_200_000_000
            && (last_sample == 0 || telemetry as i128 - last_sample as i128 >= 500_000_000),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_comparable(
    samples: i32,
    min_cpu: f64,
    max_cpu: f64,
    min_ram: f64,
    max_ram: f64,
) -> i32 {
    // Null and present NaN both fail the original finite checks.
    i32::from(
        samples == 3
            && min_cpu.is_finite()
            && max_cpu.is_finite()
            && min_ram.is_finite()
            && max_ram.is_finite()
            && min_cpu >= 0.0
            && max_cpu <= 100.0
            && max_cpu >= min_cpu
            && min_ram > 0.0
            && max_ram >= min_ram
            && max_cpu - min_cpu <= 1.5
            && max_ram - min_ram <= 96.0,
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_positive_trend(
    baseline_cpu: f64,
    baseline_ram: f64,
    candidate_cpu: f64,
    candidate_ram: f64,
    samples: i32,
) -> i32 {
    if samples < 3
        || !baseline_cpu.is_finite()
        || !baseline_ram.is_finite()
        || !candidate_cpu.is_finite()
        || !candidate_ram.is_finite()
        || !(0.0..=100.0).contains(&baseline_cpu)
        || !(0.0..=100.0).contains(&candidate_cpu)
        || baseline_ram < 0.0
        || candidate_ram < 0.0
    {
        return 0;
    }
    let cpu_drop = baseline_cpu - candidate_cpu;
    let ram_increase = candidate_ram - baseline_ram;
    i32::from(
        (cpu_drop >= 0.8 && ram_increase >= -64.0) || (ram_increase >= 96.0 && cpu_drop >= -0.5),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_matched_aba(
    baseline_cpu: f64,
    baseline_ram: f64,
    candidate_cpu: f64,
    candidate_ram: f64,
    reference_cpu: f64,
    reference_ram: f64,
    reference_samples: i32,
    ref_min_cpu: f64,
    ref_max_cpu: f64,
    ref_min_ram: f64,
    ref_max_ram: f64,
) -> i32 {
    if spanky_ai_third_party_comparable(
        reference_samples,
        ref_min_cpu,
        ref_max_cpu,
        ref_min_ram,
        ref_max_ram,
    ) != 1
        || !baseline_cpu.is_finite()
        || !baseline_ram.is_finite()
        || !reference_cpu.is_finite()
        || !reference_ram.is_finite()
        || (reference_cpu - baseline_cpu).abs() > 0.6
        || (reference_ram - baseline_ram).abs() > 128.0
    {
        return 0;
    }
    spanky_ai_third_party_positive_trend(
        reference_cpu,
        reference_ram,
        candidate_cpu,
        candidate_ram,
        3,
    )
}
