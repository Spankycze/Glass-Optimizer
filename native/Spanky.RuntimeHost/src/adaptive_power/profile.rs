use std::ptr;

use windows::core::PCWSTR;
use windows::Win32::Foundation::ERROR_FILE_NOT_FOUND;
use windows::Win32::System::Registry::{
    RegGetValueW, HKEY_LOCAL_MACHINE, REG_VALUE_TYPE, RRF_RT_REG_SZ,
};

use crate::adaptive_power_types::RuntimeMode;
use crate::logging;
use crate::native::NativeCore;

#[derive(Clone, Debug)]
pub(crate) struct AdaptivePowerProfile {
    pub(crate) core_min: i32,
    pub(crate) inc_threshold: i32,
    pub(crate) dec_threshold: i32,
    pub(crate) dec_policy: i32,
    pub(crate) perf_check_ms: i32,
}

/// Náběhové páky výkonu pro jeden zátěžový režim. Windows zjišťuje zatížení a
/// přepíná taktové stavy jen v těchto krocích, takže mají na odezvu větší dopad
/// než samotné EPP:
/// * `inc_threshold` – od kolika procent zatížení se výkon zvyšuje,
/// * `perf_check_ms` – jak často se zatížení vůbec přepočítává,
/// * `dec_time` – kolik těch kontrol musí být pod prahem, než se výkon sníží.
///   Vypršení tohoto okna drží takt přes krátké mezery v zatížení, a právě ono
///   brání mikro-zásekám po každém rámci.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub(crate) struct AdaptiveRampTargets {
    pub(crate) inc_threshold: i32,
    pub(crate) perf_check_ms: i32,
    pub(crate) dec_time: i32,
}

impl AdaptivePowerProfile {
    pub(crate) fn load(native: &NativeCore) -> Self {
        let cpu_name = read_cpu_name();
        let vendor = cpu_vendor(&cpu_name);
        // Prázdné zavolání na „Žádná baterie" by z notebooku udělalo desktopový
        // profil (core_min 100 místo 10) bez jediné stopy. Profil se i tak
        // rozhoduje pro desktop, ale fallback je pojmenovaný.
        let mobile = match native.has_system_battery() {
            Ok(mobile) => mobile,
            Err(error) => {
                logging::error(
                    "power",
                    format!("AI_POWER_PROFILE_BATTERY_UNKNOWN profil=desktop {error}"),
                    None,
                );
                false
            }
        };
        let architecture = native
            .cpu_architecture(&cpu_name, &vendor)
            .ok()
            .flatten()
            .unwrap_or_else(|| fallback_architecture(&cpu_name, &vendor));
        let (_epp, core_min, inc_threshold, dec_threshold, perf_check_ms) = if mobile {
            (28, 10, 25, 15, 20)
        } else {
            match architecture.as_str() {
                "AMD Ryzen 7000/9000" | "Intel Hybrid" => (12, 100, 10, 8, 15),
                "AMD Ryzen 3000/5000" => (20, 100, 10, 8, 15),
                "AMD" => (18, 100, 12, 8, 15),
                "Intel" => (15, 100, 12, 8, 15),
                _ => (20, 100, 15, 10, 15),
            }
        };
        Self {
            core_min,
            inc_threshold,
            dec_threshold,
            dec_policy: 1,
            perf_check_ms,
        }
    }

    /// Režimové náběhové páky. V klidu se výkon snižuje hned po první kontrole
    /// (šetří) a náběhový práh zůstává vysoký; pod zátěží naopak klesá práh i
    /// interval kontrol, aby boost naskočil dřív, než si uživatel stihne všimnout
    /// zaváhání. Doba držení taktu se násobí délkou kroku, aby setrvačnost
    /// zůstala přibližně 60 ms i při kratším intervalu – jinak by agresivnější
    /// režim paradoxně zkracoval i hold.
    pub(crate) fn ramp_targets(&self, mode: RuntimeMode) -> AdaptiveRampTargets {
        let (inc_threshold, perf_check_ms, dec_time) = match mode {
            RuntimeMode::Idle => (
                self.inc_threshold.saturating_add(4).min(30),
                self.perf_check_ms,
                1,
            ),
            RuntimeMode::Performance => (
                (self.inc_threshold - 4).max(6),
                (self.perf_check_ms - 5).max(10),
                6,
            ),
            RuntimeMode::Unknown | RuntimeMode::Balanced => {
                (self.inc_threshold, self.perf_check_ms, 4)
            }
        };
        AdaptiveRampTargets {
            inc_threshold,
            perf_check_ms,
            dec_time,
        }
    }
}

fn read_cpu_name() -> String {
    let path = r"HARDWARE\DESCRIPTION\System\CentralProcessor\0"
        .encode_utf16()
        .chain(Some(0))
        .collect::<Vec<_>>();
    let value = "ProcessorNameString"
        .encode_utf16()
        .chain(Some(0))
        .collect::<Vec<_>>();
    let mut size = 0_u32;
    // SAFETY: První dotaz jen zjišťuje velikost hodnoty a nepřebírá výstupní buffer.
    let status = unsafe {
        RegGetValueW(
            HKEY_LOCAL_MACHINE,
            PCWSTR(path.as_ptr()),
            PCWSTR(value.as_ptr()),
            RRF_RT_REG_SZ,
            None,
            None,
            Some(&mut size),
        )
    };
    if status == ERROR_FILE_NOT_FOUND {
        return fallback_cpu_name();
    }
    if status.is_err() || size == 0 || size > 16_384 || !size.is_multiple_of(2) {
        return fallback_cpu_name();
    }
    let mut bytes = vec![0_u8; size as usize];
    // SAFETY: Buffer má přesnou velikost vrácenou prvním dotazem a zůstává platný po celé operaci.
    let status = unsafe {
        RegGetValueW(
            HKEY_LOCAL_MACHINE,
            PCWSTR(path.as_ptr()),
            PCWSTR(value.as_ptr()),
            RRF_RT_REG_SZ,
            Some(ptr::from_mut(&mut REG_VALUE_TYPE::default())),
            Some(bytes.as_mut_ptr().cast()),
            Some(&mut size),
        )
    };
    if status.is_err() || size as usize > bytes.len() || !(size as usize).is_multiple_of(2) {
        return fallback_cpu_name();
    }
    let units = bytes[..size as usize]
        .as_chunks::<2>()
        .0
        .iter()
        .map(|pair| u16::from_le_bytes(*pair))
        .take_while(|unit| *unit != 0)
        .collect::<Vec<_>>();
    let text = String::from_utf16_lossy(&units).trim().to_string();
    if text.is_empty() {
        fallback_cpu_name()
    } else {
        text
    }
}

fn fallback_cpu_name() -> String {
    std::env::var("PROCESSOR_IDENTIFIER")
        .ok()
        .map(|value| value.trim().to_string())
        .filter(|value| !value.is_empty())
        .unwrap_or_else(|| "Neznámý CPU".to_string())
}

fn cpu_vendor(cpu: &str) -> String {
    let cpu = cpu.to_ascii_lowercase();
    if cpu.contains("amd") || cpu.contains("ryzen") {
        "AMD".to_string()
    } else if cpu.contains("intel") || cpu.contains("core") {
        "Intel".to_string()
    } else {
        "Generic".to_string()
    }
}

fn fallback_architecture(cpu: &str, vendor: &str) -> String {
    match vendor {
        "AMD" => {
            let tokens = cpu.split_whitespace().collect::<Vec<_>>();
            for window in tokens.windows(3) {
                if !window[0].eq_ignore_ascii_case("Ryzen")
                    || !matches!(window[1], "7" | "9" | "5" | "3")
                {
                    continue;
                }
                let model = window[2];
                let bytes = model.as_bytes();
                if bytes.len() == 4
                    && bytes[0].is_ascii_digit()
                    && bytes[1..].iter().all(u8::is_ascii_digit)
                {
                    if matches!(bytes[0], b'7' | b'8' | b'9') {
                        return "AMD Ryzen 7000/9000".to_string();
                    }
                    if matches!(bytes[0], b'3' | b'5') {
                        return "AMD Ryzen 3000/5000".to_string();
                    }
                }
            }
            if cpu.contains("Ryzen 9 9") {
                return "AMD Ryzen 7000/9000".to_string();
            }
            "AMD".to_string()
        }
        "Intel" => {
            let lower = cpu.to_ascii_lowercase();
            if lower.contains("core ultra") || lower.split_whitespace().any(intel_hybrid_model) {
                "Intel Hybrid".to_string()
            } else {
                "Intel".to_string()
            }
        }
        _ => "Generic".to_string(),
    }
}

fn intel_hybrid_model(token: &str) -> bool {
    let Some((prefix, model)) = token.split_once('-') else {
        return false;
    };
    if prefix.len() != 2
        || !matches!(prefix.as_bytes()[0], b'i' | b'I')
        || !matches!(prefix.as_bytes()[1], b'3' | b'5' | b'7' | b'9')
        || model.len() != 4
    {
        return false;
    }
    let bytes = model.as_bytes();
    bytes[0] == b'1'
        && (b'2'..=b'9').contains(&bytes[1])
        && bytes[2..].iter().all(u8::is_ascii_digit)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn profile(inc_threshold: i32, perf_check_ms: i32) -> AdaptivePowerProfile {
        AdaptivePowerProfile {
            core_min: 100,
            inc_threshold,
            dec_threshold: 8,
            dec_policy: 1,
            perf_check_ms,
        }
    }

    fn targets(inc_threshold: i32, perf_check_ms: i32, dec_time: i32) -> AdaptiveRampTargets {
        AdaptiveRampTargets {
            inc_threshold,
            perf_check_ms,
            dec_time,
        }
    }

    #[test]
    fn ramp_targets_map_every_mode_to_its_declared_steps() {
        let desktop = profile(10, 15);
        assert_eq!(
            desktop.ramp_targets(RuntimeMode::Idle),
            targets(14, 15, 1)
        );
        assert_eq!(
            desktop.ramp_targets(RuntimeMode::Balanced),
            targets(10, 15, 4)
        );
        assert_eq!(
            desktop.ramp_targets(RuntimeMode::Unknown),
            targets(10, 15, 4)
        );
        assert_eq!(
            desktop.ramp_targets(RuntimeMode::Performance),
            targets(6, 10, 6)
        );
        // Notebook: delší kontrolní krok, proto i agresivní režim musí zůstat nad
        // Windows minimem 10 ms a nad spodní mezí prahu.
        let notebook = profile(25, 20);
        assert_eq!(notebook.ramp_targets(RuntimeMode::Idle), targets(29, 20, 1));
        assert_eq!(
            notebook.ramp_targets(RuntimeMode::Performance),
            targets(21, 15, 6)
        );
    }

    #[test]
    fn ramp_targets_never_cross_the_windows_limits_or_the_hold_window() {
        for (inc, check) in [(6, 10), (10, 15), (15, 15), (25, 20)] {
            let profile = profile(inc, check);
            for mode in [
                RuntimeMode::Unknown,
                RuntimeMode::Idle,
                RuntimeMode::Balanced,
                RuntimeMode::Performance,
            ] {
                let ramp = profile.ramp_targets(mode);
                assert!((6..=30).contains(&ramp.inc_threshold), "práh {inc}/{ramp:?}");
                assert!(
                    (10..=100).contains(&ramp.perf_check_ms),
                    "krok {check}/{ramp:?}"
                );
                assert!((1..=100).contains(&ramp.dec_time), "držení {ramp:?}");
                if mode != RuntimeMode::Idle {
                    // Okno držení taktu musí zůstat v řádu desítek milisekund:
                    // kratší způsobuje mikro-zásekky, delší zbytečně žere energii.
                    let hold_ms = ramp.perf_check_ms * ramp.dec_time;
                    assert!((40..=150).contains(&hold_ms), "hold {mode:?} = {hold_ms}");
                }
            }
        }
    }
}
