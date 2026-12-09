use std::fmt::Write;

use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Globalization::{
    GetLocaleInfoEx, GetNumberFormatEx, LOCALE_INEGNUMBER, LOCALE_SDECIMAL, LOCALE_SNAN,
    LOCALE_SNEGINFINITY, LOCALE_SPOSINFINITY, LOCALE_STHOUSAND, NUMBERFMTW,
};

use super::model::TrayUpdate;
use super::win32::wide;

pub fn format_fan_rpms(rpms: [i32; 4]) -> String {
    let active: Vec<i32> = rpms.into_iter().filter(|rpm| *rpm > 100).collect();
    if active.is_empty() {
        if rpms.iter().all(|rpm| *rpm < 0) {
            "RPM —".to_owned()
        } else {
            "RPM 0".to_owned()
        }
    } else {
        let values = active
            .iter()
            .map(ToString::to_string)
            .collect::<Vec<_>>()
            .join("/");
        format!("Fan {values} RPM")
    }
}

pub fn build_tooltip(update: &TrayUpdate) -> String {
    let cpu = update
        .cpu_temp_c
        .and_then(format_csharp_zero)
        .map(|temperature| format!("{temperature}°C"))
        .unwrap_or_else(|| "—°C".to_owned());
    let mut mode = if update.profile.cpu_temp_target_enabled {
        "AUTO65".to_owned()
    } else {
        update.power_mode.clone()
    };
    if update.game_active {
        mode.push_str(" • DIABLO PERF");
    }
    if update.ai_enabled {
        if let Some(score) = update.ai_anomaly_score.filter(|&score| score >= 55) {
            let _ = write!(mode, " • AI {score}");
        } else {
            mode.push_str(" • AI AUTO");
        }
    }
    format!("CPU {cpu} • {} • {mode}", format_fan_rpms(update.rpms))
}

pub fn clip_shell_tooltip(tooltip: &str) -> String {
    let mut clipped = String::new();
    let mut units = 0usize;
    for character in tooltip.chars() {
        let character_units = character.len_utf16();
        if units + character_units > 127 {
            break;
        }
        clipped.push(character);
        units += character_units;
    }
    clipped
}

pub(super) fn prepare_tray_display_text(tooltip: &str) -> (String, String) {
    let full = if tooltip.trim().is_empty() {
        "Spankyho Fan Agent".to_owned()
    } else {
        tooltip.trim().to_owned()
    };
    (clip_shell_tooltip(&full), full)
}

fn format_csharp_zero(value: f64) -> Option<String> {
    if value.is_nan() {
        return Some(locale_string(LOCALE_SNAN, "NaN"));
    }
    if value == f64::INFINITY {
        return Some(locale_string(LOCALE_SPOSINFINITY, "Infinity"));
    }
    if value == f64::NEG_INFINITY {
        return Some(locale_string(LOCALE_SNEGINFINITY, "-Infinity"));
    }
    let decimal = locale_text(LOCALE_SDECIMAL);
    let thousand = locale_text(LOCALE_STHOUSAND);
    let negative_order = locale_text(LOCALE_INEGNUMBER);
    let negative_order = String::from_utf16_lossy(&negative_order)
        .trim_end_matches('\0')
        .parse::<u32>()
        .unwrap_or(1);
    let value_text = wide(&value.to_string());
    let format = NUMBERFMTW {
        NumDigits: 0,
        LeadingZero: 1,
        Grouping: 0,
        lpDecimalSep: PWSTR(decimal.as_ptr().cast_mut()),
        lpThousandSep: PWSTR(thousand.as_ptr().cast_mut()),
        NegativeOrder: negative_order,
    };
    // SAFETY: Všechny UTF-16 buffery jsou nulou ukončené a žijé po celé volání.
    let required = unsafe {
        GetNumberFormatEx(
            PCWSTR::null(),
            0,
            PCWSTR(value_text.as_ptr()),
            Some(&format),
            None,
        )
    };
    if required <= 0 {
        return None;
    }
    let mut output = vec![0u16; required as usize];
    // SAFETY: Výstupní buffer má vrácenou kapacitu včetně ukončovací nuly.
    let written = unsafe {
        GetNumberFormatEx(
            PCWSTR::null(),
            0,
            PCWSTR(value_text.as_ptr()),
            Some(&format),
            Some(&mut output),
        )
    };
    if written <= 0 || written as usize > output.len() {
        return None;
    }
    Some(String::from_utf16_lossy(&output[..written as usize - 1]).to_owned())
}

pub(super) fn locale_string(kind: u32, fallback: &str) -> String {
    let value = locale_text(kind);
    if value.is_empty() {
        return fallback.to_owned();
    }
    String::from_utf16_lossy(&value)
        .trim_end_matches('\0')
        .to_owned()
}

pub(super) fn locale_text(kind: u32) -> Vec<u16> {
    // SAFETY: NULL locale vybírá aktuální lokalitu a NULL buffer jen zjišťuje délku.
    let required = unsafe { GetLocaleInfoEx(PCWSTR::null(), kind, None) };
    if required <= 0 {
        return wide(if kind == LOCALE_SDECIMAL { "." } else { "" });
    }
    let mut output = vec![0u16; required as usize];
    // SAFETY: Buffer má právě vrácenou kapacitu včetně ukončovací nuly.
    let written = unsafe { GetLocaleInfoEx(PCWSTR::null(), kind, Some(&mut output)) };
    if written <= 0 || written as usize > output.len() {
        output.clear();
    } else {
        output.truncate(written as usize);
    }
    output
}

pub(super) fn format_cpu_tray_value(raw: Option<&str>) -> &str {
    let raw = raw.unwrap_or_default().trim();
    let value = strip_prefix_ignore_ascii_case(raw, "CPU ")
        .map(|value| value.trim())
        .unwrap_or(raw);
    if value.is_empty() || value == "—°C" {
        "—"
    } else {
        value
    }
}

pub(super) fn parse_fan_rpm_values(fan_text: &str) -> Option<Vec<&str>> {
    let body = strip_prefix_ignore_ascii_case(fan_text, "Fan ")?;
    let body = strip_suffix_ignore_ascii_case(body, " RPM")?;
    let values: Vec<&str> = body
        .split('/')
        .map(str::trim)
        .filter(|value| !value.is_empty())
        .collect();
    if values.is_empty() || values.len() > 4 {
        return None;
    }
    for value in &values {
        if value.is_empty()
            || !value.bytes().all(|byte| byte.is_ascii_digit())
            || value
                .parse::<i32>()
                .ok()
                .is_none_or(|rpm| !(101..=99999).contains(&rpm))
        {
            return None;
        }
    }
    Some(values)
}

pub(super) fn strip_prefix_ignore_ascii_case<'a>(value: &'a str, prefix: &str) -> Option<&'a str> {
    let head = value.get(..prefix.len())?;
    if head.eq_ignore_ascii_case(prefix) {
        Some(&value[prefix.len()..])
    } else {
        None
    }
}

fn strip_suffix_ignore_ascii_case<'a>(value: &'a str, suffix: &str) -> Option<&'a str> {
    if value.len() < suffix.len() {
        return None;
    }
    let split = value.len() - suffix.len();
    if value[split..].eq_ignore_ascii_case(suffix) {
        Some(&value[..split])
    } else {
        None
    }
}
