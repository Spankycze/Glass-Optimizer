use super::*;
use std::io::ErrorKind;

fn identity(name: &str, build: i32) -> SystemIdentity {
    SystemIdentity {
        cpu_name: name.to_owned(),
        windows_build: build,
    }
}

#[test]
fn utf16_and_text_length_measure_without_a_terminator() {
    assert!(utf16("").is_empty());
    assert_eq!(utf16("EPP").len(), 3);
    // Surrogate pairs stay two units each.
    assert_eq!(utf16("kůň").len(), 3);
    assert_eq!(text_length(&utf16("EPP")), 3);
    assert_eq!(text_length(&[]), 0);
}

#[test]
fn names_and_plans_compare_case_insensitively_including_non_ascii() {
    assert!(names_equal("Balanced", "balanced"));
    assert!(!names_equal("Balanced", "Performance"));
    // Turkish dotless i folds differently from the ASCII path, so the fallback
    // comparison must still accept the canonical lowercase spelling.
    assert!(names_equal("BALANCED", "Balanced"));
    assert!(plans_equal("Český plán", "český PLÁN"));
    assert!(!plans_equal("Český plán", "Slovenský plán"));
    assert!(plans_equal("", ""));
}

#[test]
fn every_opportunity_code_has_text_and_unknown_falls_back() {
    for code in 0..=10 {
        let text = describe_opportunity(code);
        assert!(text.starts_with("EPP učení:"), "{code}: {text}");
    }
    let fallback = describe_opportunity(11);
    assert_eq!(fallback, describe_opportunity(-1));
    assert!(fallback.contains("není dostupné"));
    assert_ne!(describe_opportunity(0), describe_opportunity(9));
}

#[test]
fn opportunity_flags_pack_each_condition_into_its_bit() {
    assert_eq!(
        opportunity_flags(false, false, false, false, false, false, false, false, None),
        0
    );
    // Only the temperature bit when nothing else fires.
    assert_eq!(
        opportunity_flags(
            false,
            false,
            false,
            false,
            false,
            false,
            false,
            false,
            Some(60.0)
        ),
        1 << 8
    );
    let all = opportunity_flags(true, true, true, true, true, true, true, true, Some(40.0));
    assert_eq!(all, 0b1_1111_1111);
    let mixed = opportunity_flags(true, false, true, false, false, true, false, true, None);
    assert_eq!(mixed, 1 | (1 << 2) | (1 << 5) | (1 << 7));
}

#[test]
fn the_saved_state_file_lives_under_program_data() {
    let path = store_path();
    assert!(path.ends_with("ai-verified-epp.json"), "{}", path.display());
    assert!(path.is_absolute(), "{}", path.display());
}

#[test]
fn an_invalid_sample_keeps_its_missing_metrics() {
    let sample = Sample::invalid(123, 4.5, 6.0, "no evidence");
    assert_eq!(sample.ticks, 123);
    assert_eq!(sample.cpu, 4.5);
    assert_eq!(sample.memory, 6.0);
    assert!(!sample.valid);
    assert!(sample.delay.is_nan());
    assert!(sample.temperature.is_none());
    assert!(sample.workload.is_empty());
    assert_eq!(sample.reason, "no evidence");
}

#[test]
fn an_ffi_sample_points_at_its_own_workload_buffer() {
    let mut sample = Sample::invalid(9, 1.0, 2.0, "ok");
    sample.workload = "Kůň".to_owned();
    sample.temperature = Some(55.5);
    let ffi = FfiSample::new(&sample);
    assert_eq!(ffi.value.ticks, 9);
    assert_eq!(ffi.value.temperature, 55.5);
    assert_eq!(ffi.value.temperature_present, 1);
    assert_eq!(ffi.value.valid, 0);
    assert_eq!(ffi.value.workload_len as usize, utf16("Kůň").len());
    // The pointer must name the buffer the wrapper keeps alive, not a temp.
    assert_eq!(ffi.value.workload, ffi._workload.as_ptr());
}

#[test]
fn a_window_round_trips_through_the_ffi_values() {
    let mut first = Sample::invalid(1, 1.0, 1.0, "a");
    first.valid = true;
    let second = Sample::invalid(2, 2.0, 2.0, "b");
    let window = ffi_window(&[first, second]);
    assert_eq!(window.len(), 2);
    let values = ffi_values(&window);
    assert_eq!(values.len(), 2);
    assert_eq!(values[0].ticks, 1);
    assert_eq!(values[0].valid, 1);
    assert_eq!(values[1].ticks, 2);
    assert_eq!(values[1].valid, 0);
    assert_eq!(values[1].temperature_present, 0);
}

#[test]
fn each_phase_names_itself_and_targets_reference_or_candidate() {
    assert_eq!(Phase::A1.as_str(), "A1");
    assert_eq!(Phase::B.as_str(), "B");
    assert_eq!(Phase::A2.as_str(), "A2");
    assert_eq!(Phase::B.target(), CANDIDATE_EPP);
    assert_eq!(Phase::A1.target(), REFERENCE_EPP);
    assert_eq!(Phase::A2.target(), REFERENCE_EPP);
}

#[test]
fn parse_identity_accepts_the_five_tab_fields() {
    let text = "probe\t26100\t9\t12\tAMD Ryzen 7 5800X";
    let parsed = parse_identity(text).expect("valid identity");
    assert_eq!(parsed.windows_build, 26100);
    assert_eq!(parsed.cpu_name, "AMD Ryzen 7 5800X");
    assert_eq!(parsed.cpu_identity(16), "AMD RYZEN 7 5800X|16");
}

#[test]
fn parse_identity_rejects_malformed_snapshots() {
    for broken in [
        "",
        "one",
        "a\tb\tc\td",
        "a\tb\tc\td\te\tf",
        "a\t\tc\td\te",
        "a\tb\tc\td\t ",
        "a\tb\tc\td\te\n",
        "a\tb\tc\td\te\0",
        "a\tzero\tc\td\te",
        "a\t-1\tc\td\te",
        "a\t0\tc\td\te",
    ] {
        assert!(parse_identity(broken).is_err(), "accepted {broken:?}");
    }
}

#[test]
fn cpu_identity_folds_the_name_and_appends_the_count() {
    assert_eq!(
        identity("  Intel Core i7 ", 8).cpu_identity(8),
        "INTEL CORE I7|8"
    );
    assert_eq!(identity("", 0).cpu_identity(1), "|1");
}

#[test]
fn a_snapshot_that_fits_is_returned_and_a_probe_refills() {
    let text = read_utf8_snapshot(|buffer, capacity| {
        let payload = b"{\"ok\":1}";
        assert!(capacity >= payload.len());
        // SAFETY: the caller hands over a buffer of the announced capacity.
        unsafe { std::ptr::copy_nonoverlapping(payload.as_ptr(), buffer, payload.len()) };
        payload.len() as isize
    })
    .expect("first read");
    assert_eq!(text, "{\"ok\":1}");

    let payload = "kůň";
    let bytes = payload.as_bytes();
    let mut calls = 0;
    let text = read_utf8_snapshot(|buffer, capacity| {
        calls += 1;
        match calls {
            1 => {
                assert_eq!(capacity, 64 * 1024);
                -2
            }
            2 => {
                assert!(buffer.is_null());
                -(bytes.len() as isize)
            }
            _ => {
                assert_eq!(capacity, bytes.len());
                // SAFETY: the probed capacity covers the payload exactly.
                unsafe { std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len()) };
                bytes.len() as isize
            }
        }
    })
    .expect("probed read");
    assert_eq!(text, payload);
    assert_eq!(calls, 3);
}

#[test]
fn a_snapshot_that_is_unavailable_or_too_large_is_refused() {
    let missing = read_utf8_snapshot(|_, _| -1).unwrap_err();
    assert_eq!(missing.kind(), ErrorKind::Other);

    let oversized = read_utf8_snapshot(|_, _| -((MAX_SNAPSHOT_BYTES as isize) + 1)).unwrap_err();
    assert_eq!(oversized.kind(), ErrorKind::InvalidData);

    let mut calls = 0;
    let overflowing = read_utf8_snapshot(|_, capacity| {
        calls += 1;
        match calls {
            1 => -2,
            2 => -8,
            _ => (capacity + 1) as isize,
        }
    })
    .unwrap_err();
    assert_eq!(overflowing.kind(), ErrorKind::InvalidData);

    let not_utf8 = read_utf8_snapshot(|buffer, _| {
        // SAFETY: the caller hands over a buffer of at least one byte.
        unsafe { *buffer = 0xFF };
        1
    })
    .unwrap_err();
    assert_eq!(not_utf8.kind(), ErrorKind::InvalidData);
}
