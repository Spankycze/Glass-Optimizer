use std::io;

use super::samples::{ffi_values, ffi_window, names_equal, FfiSample, Sample};
use super::system::read_utf8_snapshot;
use super::trial::Phase;
use super::tuner::report::{describe_opportunity, opportunity_flags};
use super::tuner::trial::plans_equal;
use super::{text_length, utf16, CANDIDATE_EPP, MAX_SNAPSHOT_BYTES, REFERENCE_EPP};

fn sample(workload: &str, temperature: Option<f64>) -> Sample {
    Sample {
        ticks: 4_242,
        cpu: 12.5,
        memory: 2_048.0,
        delay: 3.0,
        fixed_work: 7.5,
        foreground: 2.0,
        temperature,
        workload: workload.to_owned(),
        valid: true,
        reason: String::new(),
    }
}

#[test]
fn paused_trial_keeps_reporting_its_phase_target() {
    // Uzavřená brána pokus jen pozastaví a fáze zůstává, takže cíl EPP musí
    // dál odpovídat rozpracovanému A/B/A a ne výchozímu režimu.
    assert_eq!(Phase::A1.as_str(), "A1");
    assert_eq!(Phase::B.as_str(), "B");
    assert_eq!(Phase::A2.as_str(), "A2");
    assert_eq!(Phase::A1.target(), REFERENCE_EPP);
    assert_eq!(Phase::A2.target(), REFERENCE_EPP);
    assert_eq!(Phase::B.target(), CANDIDATE_EPP);
    // Kandidát je nižší EPP; pokus nikdy nežádá opak.
    assert_eq!(CANDIDATE_EPP, 12);
    assert_eq!(REFERENCE_EPP, 20);
}

#[test]
fn opportunity_flags_give_every_input_its_own_bit() {
    let single = [
        opportunity_flags(true, false, false, false, false, false, false, false, None),
        opportunity_flags(false, true, false, false, false, false, false, false, None),
        opportunity_flags(false, false, true, false, false, false, false, false, None),
        opportunity_flags(false, false, false, true, false, false, false, false, None),
        opportunity_flags(false, false, false, false, true, false, false, false, None),
        opportunity_flags(false, false, false, false, false, true, false, false, None),
        opportunity_flags(false, false, false, false, false, false, true, false, None),
        opportunity_flags(false, false, false, false, false, false, false, true, None),
        opportunity_flags(
            false,
            false,
            false,
            false,
            false,
            false,
            false,
            false,
            Some(48.0),
        ),
    ];
    for (bit, flags) in single.iter().enumerate() {
        assert_eq!(*flags, 1u32 << bit, "bit {bit}");
    }
    // Běžící pokus se pozná podle osmého bitu a ostatní vstupy ho neruší.
    assert_eq!(
        opportunity_flags(true, true, true, true, true, true, true, true, Some(48.0)),
        0x1FF
    );
}

#[test]
fn every_opportunity_code_has_its_own_explanation() {
    let fallback = describe_opportunity(-1);
    assert_eq!(fallback, describe_opportunity(i32::MIN));
    assert!(fallback.contains("není dostupné"));
    let mut messages: Vec<String> = Vec::new();
    for code in 0..=10 {
        let message = describe_opportunity(code);
        assert_ne!(message, fallback, "kód {code} vysvětluje bránu");
        assert!(
            !messages.contains(&message),
            "kód {code} opakuje jinou větu"
        );
        messages.push(message);
    }
    // Kód 8 je samotný běžící pokus, který se ukazuje i při pozastavení.
    assert!(describe_opportunity(8).contains("A/B/A"));
}

#[test]
fn plan_and_foreground_comparisons_fold_beyond_ascii() {
    // Změna plánu pokus ruší, takže porovnání musí sedět na jakýkoli zápis
    // z `powercfg`, ne jen na ASCII.
    assert!(plans_equal("Balanced", "Balanced"));
    assert!(plans_equal("BALANCED", "balanced"));
    assert!(plans_equal("Vysoký výkon", "vysoký výkon"));
    assert!(plans_equal("", ""));
    assert!(!plans_equal("Balanced", "Performance"));
    assert!(!plans_equal("Balanced", ""));
    assert!(names_equal("Chrome.exe", "chrome.exe"));
    assert!(names_equal("Přehled.exe", "přehled.exe"));
    assert!(!names_equal("chrome.exe", "msedge.exe"));
}

#[test]
fn invalid_sample_carries_no_measurement() {
    let invalid = Sample::invalid(1_234, 9.5, 300.0, "snapshot unavailable");
    assert!(!invalid.valid);
    assert_eq!(invalid.ticks, 1_234);
    assert_eq!(invalid.cpu, 9.5);
    assert_eq!(invalid.memory, 300.0);
    assert!(invalid.delay.is_nan());
    assert!(invalid.fixed_work.is_nan());
    assert!(invalid.foreground.is_nan());
    assert!(invalid.temperature.is_none());
    assert!(invalid.workload.is_empty());
    // Neplatný vzorek nesmí nativnímu porovnání předat měření ani teplotu.
    let ffi = FfiSample::new(&invalid);
    assert_eq!(ffi.value.valid, 0);
    assert_eq!(ffi.value.temperature_present, 0);
    assert_eq!(ffi.value.workload_len, 0);
    assert!(ffi.value.temperature.abs() < f64::EPSILON);
    assert!(ffi.value.fixed_work.is_nan());
}

#[test]
fn ffi_sample_keeps_the_workload_the_native_compare_reads() {
    let sample = sample("chrome.exe", Some(48.5));
    let ffi = FfiSample::new(&sample);
    assert!(!ffi.value.workload.is_null());
    let workload = unsafe {
        // SAFETY: ukazatel míří na buffer, který `FfiSample` vlastní po celou dobu života.
        std::slice::from_raw_parts(ffi.value.workload, ffi.value.workload_len as usize)
    };
    assert_eq!(workload, utf16("chrome.exe").as_slice());
    assert_eq!(text_length(workload), 10);
    assert_eq!(ffi.value.temperature_present, 1);
    assert!((ffi.value.temperature - 48.5).abs() < f64::EPSILON);
    // Okno drží buffery živé a nativnímu porovnání předává jen holé hodnoty.
    let window = ffi_window(std::slice::from_ref(&sample));
    let values = ffi_values(&window);
    assert_eq!(values.len(), 1);
    assert_eq!(values[0].workload_len, 10);
    assert_eq!(values[0].ticks, 4_242);
}

#[test]
fn snapshot_reads_directly_when_the_first_buffer_fits() {
    let text = b"rows\t1\n";
    let mut capacities = Vec::new();
    let snapshot = read_utf8_snapshot(|buffer, capacity| {
        capacities.push(capacity);
        assert!(!buffer.is_null(), "přímé čtení vždy dostane buffer");
        // SAFETY: volající předává zapisovatelný buffer o `capacity` bajtech.
        unsafe { std::ptr::copy_nonoverlapping(text.as_ptr(), buffer, text.len()) };
        text.len() as isize
    });
    assert_eq!(
        snapshot.as_deref().map_err(|error| error.kind()),
        Ok("rows\t1\n")
    );
    assert_eq!(capacities, [64 * 1024]);
}

#[test]
fn snapshot_retries_with_the_documented_size_query() {
    let text = b"rows";
    let mut calls = 0;
    let snapshot = read_utf8_snapshot(|buffer, capacity| {
        calls += 1;
        match calls {
            // Krátký první buffer odpovídá záporně udanou potřebnou velikostí.
            1 => -(text.len() as isize),
            2 => {
                assert!(buffer.is_null(), "size query nenese buffer");
                assert_eq!(capacity, 0);
                -(text.len() as isize)
            }
            _ => {
                assert_eq!(capacity, text.len());
                // SAFETY: opakovaný buffer má přesně ohlášenou velikost.
                unsafe { std::ptr::copy_nonoverlapping(text.as_ptr(), buffer, text.len()) };
                text.len() as isize
            }
        }
    });
    assert_eq!(
        snapshot.as_deref().map_err(|error| error.kind()),
        Ok("rows")
    );
    assert_eq!(calls, 3);
}

#[test]
fn snapshot_refuses_unusable_native_answers() {
    // -1 je nativní „není dostupné“ a nikdy se nesmí stát velikostí.
    let unavailable = read_utf8_snapshot(|_, _| -1);
    assert_eq!(
        unavailable.map_err(|error| error.kind()),
        Err(io::ErrorKind::Other)
    );
    // Počet za bufferem, velikost nad limitem, podruhé záporná odpověď i
    // neplatné UTF-8 se odmítají, místo aby se z nich stříhal text.
    let over_buffer = read_utf8_snapshot(|_, capacity| capacity as isize + 1);
    assert_eq!(
        over_buffer.map_err(|error| error.kind()),
        Err(io::ErrorKind::InvalidData)
    );
    let over_limit = read_utf8_snapshot(|_, _| -(MAX_SNAPSHOT_BYTES as isize + 1));
    assert_eq!(
        over_limit.map_err(|error| error.kind()),
        Err(io::ErrorKind::InvalidData)
    );
    let mut calls = 0;
    let retry_failed = read_utf8_snapshot(|_, capacity| {
        calls += 1;
        if calls == 1 || capacity == 0 {
            -8
        } else {
            -1
        }
    });
    assert_eq!(
        retry_failed.map_err(|error| error.kind()),
        Err(io::ErrorKind::InvalidData)
    );
    let not_utf8 = read_utf8_snapshot(|buffer, _capacity| {
        // SAFETY: volající předává zapisovatelný buffer o `capacity` bajtech.
        unsafe { *buffer = 0xFF };
        1
    });
    assert_eq!(
        not_utf8.map_err(|error| error.kind()),
        Err(io::ErrorKind::InvalidData)
    );
}
