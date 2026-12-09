use std::io;

use super::health::LogicalCorePeak;
use super::QUIET_SAMPLES_REQUIRED;
use crate::time::TICKS_PER_SECOND;

const SAMPLE_INTERVAL_TICKS: i64 = 30 * TICKS_PER_SECOND;
const RELAXED_SAMPLE_INTERVAL_TICKS: i64 = 45 * TICKS_PER_SECOND;

pub(super) fn state_name(value: i32) -> Option<&'static str> {
    match value {
        0 => Some("Unknown"),
        1 => Some("Memory pressure"),
        2 => Some("CPU pressure"),
        3 => Some("Single-core pressure"),
        4 => Some("Gaming"),
        5 => Some("Disk pressure"),
        6 => Some("Disk latency"),
        7 => Some("Normal"),
        _ => None,
    }
}
pub(super) fn detail_for_state(
    state: &str,
    logical_core: Option<&LogicalCorePeak>,
    sustained_logical_core_samples: i32,
) -> String {
    match state {
        "Memory pressure" => "Nízká volná RAM: odkládám nové výkonové experimenty.".to_string(),
        "CPU pressure" => "Vysoké vytížení CPU: odkládám ladění a chráním odezvu.".to_string(),
        "Single-core pressure" => {
            if sustained_logical_core_samples >= QUIET_SAMPLES_REQUIRED {
                if let Some(peak) = logical_core {
                    format!(
                        "Opakovaně přetížený logický procesor (aktuálně {}: {:.0}%): odkládám nové experimenty a chráním odezvu.",
                        peak.name, peak.percent
                    )
                } else {
                    "Opakovaně přetížený logický procesor: odkládám nové experimenty a chráním odezvu."
                        .to_string()
                }
            } else {
                "Bez zjištěného výrazného tlaku na CPU/RAM.".to_string()
            }
        }
        "Disk pressure" => {
            "Dlouhodobě vytížené úložiště: odkládám experimenty pro zachování odezvy.".to_string()
        }
        "Disk latency" => {
            "Opakovaná vysoká latence SSD/HDD: odkládám výkonové experimenty.".to_string()
        }
        "Gaming" => "Hra aktivní: bez experimentů služeb/úloh/CPU.".to_string(),
        "Unknown" => "Měření výkonu není dostupné. AI ladění je dočasně pozastaveno.".to_string(),
        _ => "Bez zjištěného výrazného tlaku na CPU/RAM.".to_string(),
    }
}
pub(super) fn utf16_terminated(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}
pub(super) fn invalid_evidence(subject: &str) -> io::Error {
    io::Error::new(
        io::ErrorKind::InvalidData,
        format!("NativeCore returned invalid {subject} evidence"),
    )
}
pub(super) fn adaptive_sample_interval_ticks(
    game_active: bool,
    last_state: &str,
    stable_normal_samples: i32,
    cpu_load_percent: f64,
    sustained_pressure: bool,
) -> i64 {
    if game_active {
        return RELAXED_SAMPLE_INTERVAL_TICKS;
    }
    if last_state == "Normal"
        && stable_normal_samples >= QUIET_SAMPLES_REQUIRED
        && !sustained_pressure
        && cpu_load_percent.is_finite()
        && cpu_load_percent < 15.0
    {
        return RELAXED_SAMPLE_INTERVAL_TICKS;
    }
    SAMPLE_INTERVAL_TICKS
}
pub(super) fn round_to_even(value: f64, digits: u32) -> f64 {
    if !value.is_finite() || digits > 15 {
        return value;
    }
    let factor = 10_f64.powi(digits as i32);
    let scaled = value * factor;
    let lower = scaled.floor();
    let fraction = scaled - lower;
    let rounded = if fraction < 0.5 {
        lower
    } else if fraction > 0.5 {
        lower + 1.0
    } else if (lower / 2.0).fract() == 0.0 {
        lower
    } else {
        lower + 1.0
    };
    rounded / factor
}
#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn adaptive_sample_interval_relaxes_during_game_and_quiet_normal() {
        assert_eq!(
            adaptive_sample_interval_ticks(true, "Gaming", 0, 55.0, false),
            RELAXED_SAMPLE_INTERVAL_TICKS
        );
        assert_eq!(
            adaptive_sample_interval_ticks(false, "Normal", QUIET_SAMPLES_REQUIRED, 8.0, false),
            RELAXED_SAMPLE_INTERVAL_TICKS
        );
        assert_eq!(
            adaptive_sample_interval_ticks(false, "Normal", QUIET_SAMPLES_REQUIRED, 25.0, false),
            SAMPLE_INTERVAL_TICKS
        );
        assert_eq!(
            adaptive_sample_interval_ticks(false, "Normal", 1, 5.0, false),
            SAMPLE_INTERVAL_TICKS
        );
        assert_eq!(
            adaptive_sample_interval_ticks(false, "Normal", QUIET_SAMPLES_REQUIRED, 5.0, true),
            SAMPLE_INTERVAL_TICKS
        );
    }
}
