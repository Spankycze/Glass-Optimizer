use std::ptr;

use windows::core::PCWSTR;
use windows::Win32::Foundation::ERROR_FILE_NOT_FOUND;
use windows::Win32::System::Registry::{
    RegGetValueW, HKEY_LOCAL_MACHINE, REG_VALUE_TYPE, RRF_RT_REG_SZ,
};

use crate::native::NativeCore;

#[derive(Clone, Debug)]
pub(crate) struct AdaptivePowerProfile {
    pub(crate) core_min: i32,
    pub(crate) inc_threshold: i32,
    pub(crate) dec_threshold: i32,
    pub(crate) dec_policy: i32,
    pub(crate) perf_check_ms: i32,
}

impl AdaptivePowerProfile {
    pub(crate) fn load(native: &NativeCore) -> Self {
        let cpu_name = read_cpu_name();
        let vendor = cpu_vendor(&cpu_name);
        let mobile = native.has_system_battery().unwrap_or(false);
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
