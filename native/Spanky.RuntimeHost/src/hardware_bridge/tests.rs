//! Focused tests for the hardware telemetry bridge contract.
//!
//! The bridge itself talks to Win32 and to the managed reader, so the tests pin
//! the parts the recent commits moved: the registration stamp compared here and
//! written by setup, the retryable move errors, the version/schema gates the
//! reader applies, and the finite-only serialisation of sensor values.

use super::part1::*;
use super::part2::*;
use super::*;

fn bridge_snapshot(
    version: &str,
    elevated: bool,
    schema: Option<i32>,
) -> HardwareTelemetryBridgeSnapshot {
    HardwareTelemetryBridgeSnapshot {
        updated_utc: DotNetDateTime::utc_now(),
        process_id: 0,
        version: version.to_string(),
        elevated,
        cpu_temp_c: None,
        cpu_sensor: String::new(),
        cpu_name: String::new(),
        cpu_load_percent: None,
        effective_clock_mhz: None,
        package_power_w: None,
        schema_version: schema,
        motherboard_temp_c: None,
        motherboard_sensor: None,
    }
}

#[test]
fn finite_keeps_only_real_numbers() {
    assert_eq!(finite(Some(1.5)), Some(1.5));
    assert_eq!(finite(Some(0.0)), Some(0.0));
    assert_eq!(finite(Some(f64::NAN)), None);
    assert_eq!(finite(Some(f64::INFINITY)), None);
    assert_eq!(finite(None), None);
}

#[test]
fn registration_matches_is_ordinal_and_case_insensitive() {
    let expected =
        r"17.155.0|C:\Program Files\Spankyho Optimizer\SpankyhoOptimizer.RuntimeHost.exe";
    assert!(registration_matches(expected, expected));
    assert!(registration_matches(
        &expected.to_ascii_uppercase(),
        expected
    ));
    assert!(!registration_matches(
        r"17.155.0|C:\Program Files\Spankyho Optimizer\SpankyhoOptimizer.exe",
        expected
    ));
    // Trimming happens on read; the matcher compares what the file said.
    assert!(!registration_matches(" 17.155.0|x", "17.155.0|x"));
}

#[test]
fn registration_value_needs_a_path_and_stamps_the_version() {
    assert_eq!(registration_value(Path::new("")), None);
    let value = registration_value(Path::new(
        r"C:\Program Files\Spankyho Optimizer\SpankyhoOptimizer.RuntimeHost.exe",
    ))
    .expect("an absolute path resolves");
    assert!(
        value.starts_with(&format!("{}|", current_version())),
        "{value}"
    );
    assert!(
        value
            .to_ascii_lowercase()
            .ends_with(r"spankyhooptimizer.runtimehost.exe"),
        "{value}"
    );
}

#[test]
fn trusted_source_path_only_accepts_the_program_files_location() {
    assert!(!is_trusted_source_path(Path::new("")));
    let temp = std::env::temp_dir().join("SpankyhoOptimizer.RuntimeHost.exe");
    assert!(!is_trusted_source_path(&temp));
}

#[test]
fn paths_equal_ignore_case_stays_ordinal() {
    assert!(paths_equal_ignore_case(
        Path::new(r"C:\Program Files\Spankyho Optimizer"),
        Path::new(r"c:\program files\spankyho optimizer"),
    ));
    assert!(!paths_equal_ignore_case(
        Path::new(r"C:\Program Files\Spankyho Optimizer"),
        Path::new(r"C:\Program Files\Spankyho Optimizer2"),
    ));
}

#[test]
fn retryable_move_errors_cover_denials_and_locks() {
    assert!(is_retryable_move_error(&io::Error::from(
        io::ErrorKind::PermissionDenied
    )));
    for code in [
        ERROR_ACCESS_DENIED,
        ERROR_SHARING_VIOLATION,
        ERROR_LOCK_VIOLATION,
    ] {
        assert!(
            is_retryable_move_error(&io::Error::from_raw_os_error(code)),
            "{code}"
        );
    }
    assert!(!is_retryable_move_error(&io::Error::from_raw_os_error(2)));
    assert!(!is_retryable_move_error(&io::Error::from(
        io::ErrorKind::NotFound
    )));
}

#[test]
fn current_version_snapshot_needs_elevation_and_the_same_version() {
    let version = current_version();
    assert!(is_current_version_snapshot(
        &bridge_snapshot(&version, true, Some(1)),
        &version
    ));
    assert!(is_current_version_snapshot(
        &bridge_snapshot(&version.to_ascii_uppercase(), true, Some(1)),
        &version
    ));
    assert!(!is_current_version_snapshot(
        &bridge_snapshot(&version, false, Some(1)),
        &version
    ));
    assert!(!is_current_version_snapshot(
        &bridge_snapshot("17.154.0", true, Some(1)),
        &version
    ));
}

#[test]
fn snapshot_compatibility_trusts_the_schema_gate() {
    assert!(is_snapshot_compatible(
        &bridge_snapshot("0.0.1", false, Some(1)),
        "17.155.0"
    ));
    assert!(!is_snapshot_compatible(
        &bridge_snapshot("17.155.0", true, Some(2)),
        "17.155.0"
    ));
    // Schema 0 is the legacy marker and falls through to the version rules.
    assert!(is_snapshot_compatible(
        &bridge_snapshot("17.155.0", true, Some(0)),
        "17.155.0"
    ));
}

#[test]
fn snapshot_compatibility_accepts_a_same_wave_bridge() {
    assert!(is_snapshot_compatible(
        &bridge_snapshot("17.155.0", true, None),
        "17.155.0"
    ));
    // A bridge up to two builds behind the app is still the same wave.
    assert!(is_snapshot_compatible(
        &bridge_snapshot("17.155.0", true, None),
        "17.155.2"
    ));
    assert!(!is_snapshot_compatible(
        &bridge_snapshot("17.155.0", true, None),
        "17.155.3"
    ));
    // The minor component is the wave: one wave off is not compatible.
    assert!(!is_snapshot_compatible(
        &bridge_snapshot("17.153.0", true, None),
        "17.155.0"
    ));
    assert!(!is_snapshot_compatible(
        &bridge_snapshot("17.156.0", true, None),
        "17.155.0"
    ));
    assert!(!is_snapshot_compatible(
        &bridge_snapshot("16.155.0", true, None),
        "17.155.0"
    ));
    assert!(!is_snapshot_compatible(
        &bridge_snapshot("15.4.593", true, None),
        "17.155.0"
    ));
    assert!(!is_snapshot_compatible(
        &bridge_snapshot("not a version", true, None),
        "17.155.0"
    ));
}

#[test]
fn read_registration_trims_and_reports_a_missing_stamp() {
    let dir = std::env::temp_dir().join(format!("spanky-hb-test-{}", std::process::id()));
    std::fs::create_dir_all(&dir).expect("temp dir");
    let stamp = dir.join("registration.txt");
    std::fs::write(&stamp, b"17.155.0|C:\\x\r\n").expect("write stamp");
    assert_eq!(
        read_registration(&stamp).expect("read stamp"),
        Some("17.155.0|C:\\x".to_string())
    );
    assert_eq!(
        read_registration(&dir.join("absent.txt")).expect("missing stamp"),
        None
    );
    let oversized = dir.join("oversized.txt");
    std::fs::write(&oversized, vec![b'a'; 32 * 1024 + 1]).expect("write oversized");
    assert_eq!(
        read_registration(&oversized)
            .expect_err("size limit")
            .kind(),
        io::ErrorKind::InvalidData
    );
    let _ = std::fs::remove_dir_all(&dir);
}
