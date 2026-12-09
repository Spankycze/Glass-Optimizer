//! Coverage for the paths the recent commits touched: the state naming, detail
//! strings, rounding and sampling interval the `smoothness.rs` split moved into
//! `policy`, the `FreeRamGiB` key the cross-language alignment restored, and the
//! memory, logical-core and PDH readers the sampling pipeline depends on.

use std::sync::Mutex;

use super::exports::SmoothnessExports;
use super::health::{AiSystemSmoothnessHealth, LogicalCorePeak};
use super::policy::{
    adaptive_sample_interval_ticks, detail_for_state, round_to_even, state_name, utf16_terminated,
};
use super::readers::{read_disk_pdh, read_logical_cpu_peak, read_physical_memory};
use super::QUIET_SAMPLES_REQUIRED;
use crate::time::{DotNetDateTime, TICKS_PER_SECOND};

unsafe extern "C" fn silent_cpu_load_valid(_: f64) -> i32 {
    0
}
unsafe extern "C" fn silent_physical_memory(_: *mut u64, _: *mut u64) -> i32 {
    0
}
unsafe extern "C" fn silent_logical_peak(_: *mut u8, _: usize, _: *mut f64) -> usize {
    0
}
unsafe extern "C" fn silent_disk_pdh(_: *mut f64, _: *mut f64) -> i32 {
    0
}
unsafe extern "C" fn silent_streak(_: i32, _: f64, _: f64) -> i32 {
    0
}
#[allow(clippy::too_many_arguments)]
unsafe extern "C" fn silent_evaluate(
    _: f64,
    _: f64,
    _: f64,
    _: u8,
    _: u8,
    _: f64,
    _: i32,
    _: u8,
    _: f64,
    _: i32,
    _: i32,
) -> i32 {
    0
}
unsafe extern "C" fn silent_latency_pressure(_: u8, _: u8, _: f64, _: u8, _: f64) -> i32 {
    0
}
unsafe extern "C" fn silent_sample_gap(_: i64) -> i32 {
    0
}
unsafe extern "C" fn silent_recovery(_: i32, _: i64, _: i64, _: i64) -> i32 {
    0
}
unsafe extern "C" fn silent_fresh(_: i64, _: u8, _: i64, _: u8, _: i64) -> i32 {
    0
}
#[allow(clippy::too_many_arguments)]
unsafe extern "C" fn silent_dangerous_after_applying(
    _: u8,
    _: i64,
    _: u8,
    _: f64,
    _: f64,
    _: f64,
    _: *const u16,
    _: u8,
    _: f64,
    _: u8,
    _: f64,
    _: i32,
    _: u8,
    _: f64,
    _: i64,
    _: u8,
) -> i32 {
    0
}

/// Export table where every call reports "no evidence"; each reader test swaps
/// in the one export it exercises.
fn stub_exports() -> SmoothnessExports {
    SmoothnessExports {
        cpu_load_valid: silent_cpu_load_valid,
        read_physical_memory: silent_physical_memory,
        read_logical_cpu_peak: silent_logical_peak,
        read_disk_pdh: silent_disk_pdh,
        logical_core_next_streak: silent_streak,
        evaluate: silent_evaluate,
        disk_latency_pressure: silent_latency_pressure,
        sample_gap_reset_required: silent_sample_gap,
        recovery_allows_experiment: silent_recovery,
        recovery_remaining_seconds: silent_recovery,
        fresh: silent_fresh,
        dangerous_after_applying: silent_dangerous_after_applying,
    }
}

static MEMORY: Mutex<Option<(i32, u64, u64)>> = Mutex::new(None);

unsafe extern "C" fn physical_memory_from_static(total: *mut u64, available: *mut u64) -> i32 {
    let guard = MEMORY
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner());
    let Some((result, total_value, available_value)) = *guard else {
        return 0;
    };
    unsafe {
        *total = total_value;
        *available = available_value;
    }
    result
}

#[test]
fn physical_memory_rejects_zero_totals_and_impossible_available_bytes() {
    // Každá neshoda by dala dělení nulou nebo `used_percent` mimo rozsah;
    // čtečka ji musí odmítnout jako neplatný důkaz, ne poslat dál.
    let exports = SmoothnessExports {
        read_physical_memory: physical_memory_from_static,
        ..stub_exports()
    };
    let set = |value| {
        *MEMORY
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner()) = Some(value);
    };

    set((1, 16 * 1_073_741_824, 8 * 1_073_741_824));
    assert_eq!(
        read_physical_memory(exports).expect("valid reading"),
        (16 * 1_073_741_824, 8 * 1_073_741_824)
    );

    for (name, reading) in [
        ("failed read", (0, 16 * 1_073_741_824, 8 * 1_073_741_824)),
        ("zero total", (1, 0, 0)),
        (
            "available above total",
            (1, 8 * 1_073_741_824, 9 * 1_073_741_824),
        ),
    ] {
        set(reading);
        let error = read_physical_memory(exports).expect_err(name);
        assert_eq!(error.kind(), std::io::ErrorKind::InvalidData, "{name}");
        assert_eq!(
            error.to_string(),
            "NativeCore returned invalid physical memory evidence",
            "{name}"
        );
    }
}

static PEAK: Mutex<Option<(Vec<u8>, f64)>> = Mutex::new(None);

unsafe extern "C" fn logical_peak_from_static(
    name: *mut u8,
    capacity: usize,
    percent: *mut f64,
) -> usize {
    let guard = PEAK.lock().unwrap_or_else(|poisoned| poisoned.into_inner());
    let Some((text, value)) = guard.as_ref() else {
        return 0;
    };
    let written = text.len().min(capacity);
    unsafe {
        std::ptr::copy_nonoverlapping(text.as_ptr(), name, written);
        *percent = *value;
    }
    text.len()
}

#[test]
fn logical_core_peak_needs_a_terminated_name_and_a_sane_percent() {
    let exports = SmoothnessExports {
        read_logical_cpu_peak: logical_peak_from_static,
        ..stub_exports()
    };
    let set = |text: &[u8], percent: f64| {
        *PEAK.lock().unwrap_or_else(|poisoned| poisoned.into_inner()) =
            Some((text.to_vec(), percent));
    };

    set(b"CPU 3\0", 62.4);
    let peak = read_logical_cpu_peak(exports).expect("terminated name is valid evidence");
    assert_eq!(peak.name, "CPU 3");
    assert_eq!(peak.percent, 62.4);

    for (name, text, percent) in [
        ("unterminated name", &b"CPU 3"[..], 62.4),
        (
            "terminator missing at the reported end",
            &b"CPU 3\0extra"[..],
            62.4,
        ),
        ("percent above 100", &b"CPU 3\0"[..], 101.0),
        ("negative percent", &b"CPU 3\0"[..], -1.0),
        ("not a number", &b"CPU 3\0"[..], f64::NAN),
        ("blank name", &b"\0"[..], 62.4),
    ] {
        set(text, percent);
        assert!(read_logical_cpu_peak(exports).is_none(), "{name}");
    }
}

static DISK: Mutex<Option<(i32, f64, f64)>> = Mutex::new(None);

unsafe extern "C" fn disk_pdh_from_static(busy: *mut f64, latency_seconds: *mut f64) -> i32 {
    let guard = DISK.lock().unwrap_or_else(|poisoned| poisoned.into_inner());
    let Some((result, busy_value, latency_value)) = *guard else {
        return 0;
    };
    unsafe {
        *busy = busy_value;
        *latency_seconds = latency_value;
    }
    result
}

#[test]
fn disk_readings_clamp_busy_and_convert_only_plausible_latency() {
    let exports = SmoothnessExports {
        read_disk_pdh: disk_pdh_from_static,
        ..stub_exports()
    };
    let set = |value| {
        *DISK.lock().unwrap_or_else(|poisoned| poisoned.into_inner()) = Some(value);
    };

    set((1, 120.0, 0.005));
    let (busy, latency_ms) = read_disk_pdh(exports);
    assert_eq!(busy, Some(100.0));
    assert_eq!(latency_ms, Some(5.0));

    // PDH vrací -1 s, když čítač latence chybí; ze záporné hodnoty se nesmí
    // stát nula milisekund, jinak by se tlak na disk nikdy nerozpoznal.
    set((1, 40.0, -1.0));
    assert_eq!(read_disk_pdh(exports), (Some(40.0), None));

    set((1, 40.0, 30.0));
    assert_eq!(read_disk_pdh(exports).1, None);

    for (name, reading) in [
        ("failed read", (0, 40.0, 0.001)),
        ("not a number", (1, f64::NAN, 0.001)),
    ] {
        set(reading);
        assert_eq!(read_disk_pdh(exports), (None, None), "{name}");
    }
}

#[test]
fn every_pressure_code_keeps_its_published_state_name() {
    // Managed strana porovnává přesné řetězce ("Normal", "Single-core pressure"),
    // takže posun kódů by tiše vypnul brány experimentů.
    let names = [
        "Unknown",
        "Memory pressure",
        "CPU pressure",
        "Single-core pressure",
        "Gaming",
        "Disk pressure",
        "Disk latency",
        "Normal",
    ];
    for (code, expected) in names.iter().enumerate() {
        assert_eq!(state_name(code as i32), Some(*expected), "code {code}");
    }
    assert_eq!(state_name(-1), None);
    assert_eq!(state_name(names.len() as i32), None);
}

#[test]
fn single_core_detail_names_the_peak_only_once_the_streak_is_sustained() {
    let peak = LogicalCorePeak {
        percent: 97.4,
        name: "CPU 5".to_string(),
    };

    // Nesouvislý vzorek nesmí uživatele strašit jménem jádra.
    assert_eq!(
        detail_for_state(
            "Single-core pressure",
            Some(&peak),
            QUIET_SAMPLES_REQUIRED - 1
        ),
        "Bez zjištěného výrazného tlaku na CPU/RAM."
    );
    assert_eq!(
        detail_for_state("Single-core pressure", Some(&peak), QUIET_SAMPLES_REQUIRED),
        "Opakovaně přetížený logický procesor (aktuálně CPU 5: 97%): odkládám nové experimenty a chráním odezvu."
    );
    assert_eq!(
        detail_for_state("Single-core pressure", None, QUIET_SAMPLES_REQUIRED),
        "Opakovaně přetížený logický procesor: odkládám nové experimenty a chráním odezvu."
    );
}

#[test]
fn pressure_details_stay_paired_with_their_state() {
    assert_eq!(
        detail_for_state("Gaming", None, 0),
        "Hra aktivní: bez experimentů služeb/úloh/CPU."
    );
    assert_eq!(
        detail_for_state("Unknown", None, 0),
        "Měření výkonu není dostupné. AI ladění je dočasně pozastaveno."
    );
    // Neznámý stav i "Normal" sdílejí uklidňující text; managed strana na něm
    // staví popisek v UI.
    for state in ["Normal", "neznámý stav"] {
        assert_eq!(
            detail_for_state(state, None, 0),
            "Bez zjištěného výrazného tlaku na CPU/RAM."
        );
    }
    assert!(detail_for_state("Memory pressure", None, 0).starts_with("Nízká volná RAM"));
    assert!(detail_for_state("Disk latency", None, 0).starts_with("Opakovaná vysoká latence"));
}

#[test]
fn rounded_health_values_use_bankers_rounding() {
    // Managed JSON se čte case-sensitivně a porovnává; půlky musí zaokrouhlit
    // stejně jako .NET `Math.Round`, tedy na sudé číslo.
    assert_eq!(round_to_even(0.5, 0), 0.0);
    assert_eq!(round_to_even(1.5, 0), 2.0);
    assert_eq!(round_to_even(2.5, 0), 2.0);
    assert_eq!(round_to_even(3.5, 0), 4.0);
    assert_eq!(round_to_even(24.25, 1), 24.2);
    assert_eq!(round_to_even(24.35, 1), 24.4);
    assert_eq!(round_to_even(7.125, 2), 7.12);
    assert_eq!(round_to_even(7.135, 2), 7.14);
    // Nekonečna ani příliš mnoho míst se nezaokrouhlují, aby se nezměnil typ.
    assert!(round_to_even(f64::NAN, 1).is_nan());
    assert_eq!(round_to_even(f64::INFINITY, 1), f64::INFINITY);
    assert_eq!(
        round_to_even(1.234_567_890_123_456_7, 16),
        1.234_567_890_123_456_7
    );
}

#[test]
fn only_quiet_normal_samples_relax_the_sampling_interval() {
    // Nečitelná zátěž CPU nesmí prodloužit interval; jinak by se tlak na systém
    // přehlédl právě ve chvíli, kdy ho měření potřebuje zachytit.
    let relaxed = adaptive_sample_interval_ticks(true, "Gaming", 0, 55.0, false);
    assert_eq!(
        adaptive_sample_interval_ticks(false, "Normal", QUIET_SAMPLES_REQUIRED, 5.0, false),
        relaxed
    );
    for (name, load) in [
        ("not a number", f64::NAN),
        ("infinite", f64::INFINITY),
        ("at the threshold", 15.0),
    ] {
        assert_eq!(
            adaptive_sample_interval_ticks(false, "Normal", QUIET_SAMPLES_REQUIRED, load, false),
            30 * TICKS_PER_SECOND,
            "{name}"
        );
    }
}

#[test]
fn persisted_health_keeps_the_free_ram_key_the_managed_reader_expects() {
    let health = AiSystemSmoothnessHealth {
        updated_utc: DotNetDateTime::UNIX_EPOCH,
        cpu_load_percent: 12.5,
        used_ram_percent: 48.0,
        free_ram_gib: 7.25,
        state: "Normal".to_string(),
        detail: "Bez zjištěného výrazného tlaku na CPU/RAM.".to_string(),
        game_active: false,
        disk_busy_percent: Some(4.0),
        disk_latency_ms: None,
        recovery_wait_seconds: 0,
        hottest_logical_processor_percent: Some(31.0),
        hottest_logical_processor: "CPU 1".to_string(),
        logical_core_pressure_samples: 0,
    };
    let json = serde_json::to_string(&health).expect("health serializes");

    // PascalCase z `free_ram_gib` je `FreeRamGib`; managed čtečka zná jen
    // `FreeRamGiB` a case-sensitivní převod by volnou RAM ztratil.
    assert!(json.contains("\"FreeRamGiB\":7.25"), "{json}");
    assert!(!json.contains("FreeRamGib"), "{json}");
    for key in [
        "\"UpdatedUtc\":\"",
        "\"CpuLoadPercent\":12.5",
        "\"UsedRamPercent\":48.0",
        "\"State\":\"Normal\"",
        "\"GameActive\":false",
        "\"DiskBusyPercent\":4.0",
        "\"DiskLatencyMs\":null",
        "\"RecoveryWaitSeconds\":0",
        "\"HottestLogicalProcessorPercent\":31.0",
        "\"HottestLogicalProcessor\":\"CPU 1\"",
        "\"LogicalCorePressureSamples\":0",
    ] {
        assert!(json.contains(key), "{key} missing from {json}");
    }

    let parsed: AiSystemSmoothnessHealth = serde_json::from_str(&json).expect("round trip");
    assert_eq!(parsed.free_ram_gib, 7.25);
    assert_eq!(parsed.state, "Normal");
    assert_eq!(parsed.detail, health.detail);
    assert_eq!(parsed.updated_utc, DotNetDateTime::UNIX_EPOCH);
}

#[test]
fn state_names_are_handed_to_nativecore_as_terminated_utf16() {
    // `smoothness_fresh` i `ai_dangerous_after_applying` čtou stav jako
    // null-terminated UTF-16; chybějící terminační nula posune celý stav.
    let value = utf16_terminated("Single-core pressure");
    assert_eq!(
        &value[..4],
        &[b'S' as u16, b'i' as u16, b'n' as u16, b'g' as u16]
    );
    assert_eq!(value.last(), Some(&0));
    assert_eq!(value.iter().filter(|unit| **unit == 0).count(), 1);
    assert_eq!(utf16_terminated(""), vec![0]);
}
