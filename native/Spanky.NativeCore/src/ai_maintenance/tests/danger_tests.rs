use super::*;

#[test]
fn fresh_identity_and_clock_kind_gates_fail_closed() {
    let normal = units("Normal");
    assert!(super::danger::fresh_identity_valid(&normal, 1, 0));
    assert!(!super::danger::fresh_identity_valid(&normal, 0, 0));
    assert!(!super::danger::fresh_identity_valid(&normal, 1, 1));
    assert!(!super::danger::fresh_identity_valid(&units("Gaming"), 1, 0));
    assert!(super::danger::fresh_clock_kinds_valid(
        KIND_UTC, KIND_UTC, 0, KIND_NULL, 0, KIND_NULL
    ));
    assert!(super::danger::fresh_clock_kinds_valid(
        KIND_UTC, KIND_UTC, 1, KIND_UTC, 1, KIND_UTC
    ));
    assert!(!super::danger::fresh_clock_kinds_valid(
        0, KIND_UTC, 0, KIND_NULL, 0, KIND_NULL
    ));
    assert!(!super::danger::fresh_clock_kinds_valid(
        KIND_UTC, 0, 0, KIND_UTC, 0, KIND_UTC
    ));
    assert!(!super::danger::fresh_clock_kinds_valid(
        KIND_UTC, KIND_UTC, 1, 0, 0, KIND_UTC
    ));
    assert!(!super::danger::fresh_clock_kinds_valid(
        KIND_UTC, KIND_UTC, 0, KIND_UTC, 1, 0
    ));
}
#[test]
fn fresh_free_ram_and_stamp_window_limits() {
    assert!(super::danger::fresh_free_ram_valid(1024.0));
    assert!(!super::danger::fresh_free_ram_valid(0.0));
    assert!(!super::danger::fresh_free_ram_valid(16384.1));
    assert!(!super::danger::fresh_free_ram_valid(f64::NAN));
    assert!(super::danger::fresh_stamp_window_valid(
        0, 0, 1000, 0, 0, 1000
    ));
    assert!(!super::danger::fresh_stamp_window_valid(
        0, 0, 1001, 0, 0, 1000
    ));
    assert!(!super::danger::fresh_stamp_window_valid(
        1, 1001, 1000, 0, 0, 1000
    ));
    assert!(!super::danger::fresh_stamp_window_valid(
        1,
        1000 - 10 * TPS,
        1000,
        0,
        0,
        1000
    ));
    assert!(super::danger::fresh_stamp_window_valid(
        1,
        1000 - 15 * TPS,
        1000,
        0,
        0,
        1000
    ));
    assert!(!super::danger::fresh_stamp_window_valid(
        0, 0, 1000, 1, 1000, 1000
    ));
    assert!(super::danger::fresh_stamp_window_valid(
        0, 0, 1000, 1, 999, 1000
    ));
}
#[test]
fn danger_gate_flags_missing_stale_and_noisy_evidence() {
    let normal = units("Normal");
    let gaming = units("Gaming");
    let idle = units("Idle");
    let fresh = 639_000_000_000_000_000;
    assert!(!danger_sample(&normal, 1, fresh, 40.0, 50.0, 4096.0));
    assert!(!danger_sample(&gaming, 1, fresh, 40.0, 50.0, 4096.0));
    assert!(danger_sample(&normal, 0, fresh, 40.0, 50.0, 4096.0));
    assert!(danger_sample_at(
        &normal,
        1,
        fresh - 200 * TPS,
        40.0,
        50.0,
        4096.0,
        fresh
    ));
    assert!(danger_sample_at(
        &normal,
        1,
        fresh + 1000,
        40.0,
        50.0,
        4096.0,
        fresh
    ));
    assert!(danger_sample(&idle, 1, fresh, 40.0, 50.0, 4096.0));
    assert!(danger_sample(&normal, 1, fresh, 80.0, 50.0, 4096.0));
    assert!(danger_sample(&normal, 1, fresh, 40.0, 101.0, 4096.0));
    assert!(danger_sample(&normal, 1, fresh, 40.0, 50.0, 1.0));
    assert!(danger_sample(&normal, 1, fresh, 40.0, 95.0, 2.0));
    assert!(!danger_sample(&normal, 1, fresh, 40.0, 95.0, 8.0));
}
#[test]
fn danger_gate_flags_disk_core_and_saturation_limits() {
    let normal = units("Normal");
    let fresh = 639_000_000_000_000_000;
    let now = fresh + 10;
    let healthy = |disk_present: u8, disk: f64, latency_present: u8, latency: f64, cores: i32| {
        super::danger::dangerous_after_applying(
            1,
            fresh,
            KIND_UTC,
            40.0,
            50.0,
            4096.0,
            &normal,
            disk_present,
            disk,
            latency_present,
            latency,
            cores,
            0,
            0.0,
            now,
            KIND_UTC,
        )
    };
    assert!(healthy(1, 101.0, 0, 0.0, 2));
    assert!(healthy(0, 0.0, 1, -1.0, 2));
    assert!(healthy(0, 0.0, 0, 0.0, 4));
    assert!(healthy(0, 0.0, 0, 0.0, -1));
    assert!(healthy(1, 96.0, 1, 60.0, 2));
    assert!(!healthy(1, 90.0, 1, 60.0, 2));
    assert!(!healthy(1, 96.0, 0, 0.0, 2));
}
