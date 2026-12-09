//! The yes/no answers read from tool output text.

use super::DIGIT_1;
use super::DIGIT_2;
use super::DIGIT_9;
use super::EXOSTENZA_MODEL;
use super::EXOSTENZA_VENDOR;
use super::FAMILY_DIGITS;
use super::HYPHEN;
use super::LINE_FEED;
use super::PLATFORM_CLOCK_VALUES;
use super::RYZEN_CURRENT;
use super::RYZEN_PREVIOUS;
use super::TRANSITION_DISABLED;
use super::TRANSITION_KEYWORDS;
use super::UNDERSCORE;
use crate::tool_output::provability::characters_are_provable;
use crate::tool_output::provability::fold_and_digit_are_provable;
use crate::tool_output::provability::terminators_are_provable;
use crate::tool_output::text::at_line_start;
use crate::tool_output::text::contains_ascii_literal;
use crate::tool_output::text::contains_ignore_case;
use crate::tool_output::text::equals_ascii_literal;
use crate::tool_output::text::equals_ordinal;
use crate::tool_output::text::is_ascii_alphanumeric;
use crate::tool_output::text::is_ascii_digit;
use crate::tool_output::text::literal;
use crate::tool_output::text::space_run;
use crate::tool_output::text::space_to_line_end;

/// `(?im)^\s*<name>\s+<value>\s*$` for one value or any of a fixed set.
pub(crate) fn flag_line(units: &[u16], name: &str, values: &[&str]) -> bool {
    (0..=units.len())
        .filter(|&at| at_line_start(units, at))
        .any(|at| {
            let Some(after_name) = literal(units, space_run(units, at), name) else {
                return false;
            };
            let after_gap = space_run(units, after_name);
            if after_gap == after_name {
                return false;
            }
            values.iter().any(|value| {
                literal(units, after_gap, value).is_some_and(|end| space_to_line_end(units, end))
            })
        })
}

/// `(?im)(teredo|isatap|6to4|privacy|temporary|randomize).*?(disabled|zakáz|vypnut)`.
/// `.` is every unit but LF, so the keyword and the disable word have to sit
/// inside one LF-delimited line, and the lazy `.*?` of a boolean match only says
/// "somewhere later on that line".
pub(crate) fn transition_line(units: &[u16]) -> bool {
    for at in 0..units.len() {
        let Some(after_keyword) = TRANSITION_KEYWORDS
            .iter()
            .find_map(|keyword| literal(units, at, keyword))
        else {
            continue;
        };
        let line_end = units[after_keyword..]
            .iter()
            .position(|&unit| unit == LINE_FEED)
            .map_or(units.len(), |break_at| after_keyword + break_at);
        let found = TRANSITION_DISABLED.iter().any(|needle| {
            let width = needle.encode_utf16().count();
            line_end >= after_keyword + width
                && (after_keyword..=(line_end - width))
                    .any(|start| literal(units, start, needle).is_some())
        });
        if found {
            return true;
        }
    }
    false
}

/// `Ryzen\s+(7|9|5|3)\s+<hundreds>\d{3}` for one of the two generation sets.
pub(crate) fn ryzen_generation(units: &[u16], hundreds: &[u16]) -> bool {
    for at in 0..units.len() {
        let Some(after_vendor) = literal(units, at, "Ryzen") else {
            continue;
        };
        let family_at = space_run(units, after_vendor);
        if family_at == after_vendor {
            continue;
        }
        let Some(&family) = units.get(family_at) else {
            continue;
        };
        if !FAMILY_DIGITS.contains(&family) {
            continue;
        }
        let hundreds_at = space_run(units, family_at + 1);
        if hundreds_at == family_at + 1 {
            continue;
        }
        if !units
            .get(hundreds_at)
            .is_some_and(|&h| hundreds.contains(&h))
        {
            continue;
        }
        let digits = hundreds_at + 1;
        if units.len() < digits + 3 {
            continue;
        }
        if units[digits..digits + 3]
            .iter()
            .all(|&unit| is_ascii_digit(unit))
        {
            return true;
        }
    }
    false
}

/// `i[3579]-1[2-9]\d{3}` for the Intel parts with efficient cores.
pub(crate) fn intel_hybrid_generation(units: &[u16]) -> bool {
    for at in 0..units.len() {
        let Some(after_letter) = literal(units, at, "i") else {
            continue;
        };
        let Some(&family) = units.get(after_letter) else {
            continue;
        };
        if !FAMILY_DIGITS.contains(&family) {
            continue;
        }
        if units.get(after_letter + 1) != Some(&HYPHEN)
            || units.get(after_letter + 2) != Some(&DIGIT_1)
        {
            continue;
        }
        let Some(&tens) = units.get(after_letter + 3) else {
            continue;
        };
        if !(DIGIT_2..=DIGIT_9).contains(&tens) {
            continue;
        }
        let digits = after_letter + 4;
        if units.len() < digits + 3 {
            continue;
        }
        if units[digits..digits + 3]
            .iter()
            .all(|&unit| is_ascii_digit(unit))
        {
            return true;
        }
    }
    false
}

/// The architecture label of a CPU name, or `None` for a text whose character
/// classes `Regex` and this module could answer differently.
pub(crate) fn cpu_architecture(cpu: &[u16], vendor: &[u16]) -> Option<&'static str> {
    if !fold_and_digit_are_provable(cpu) {
        return None;
    }
    if equals_ordinal(vendor, "AMD") {
        if ryzen_generation(cpu, &RYZEN_CURRENT) || contains_ignore_case(cpu, "Ryzen 9 9") {
            return Some("AMD Ryzen 7000/9000");
        }
        if ryzen_generation(cpu, &RYZEN_PREVIOUS) {
            return Some("AMD Ryzen 3000/5000");
        }
        return Some("AMD");
    }
    if equals_ordinal(vendor, "Intel") {
        if contains_ignore_case(cpu, "Core Ultra") || intel_hybrid_generation(cpu) {
            return Some("Intel Hybrid");
        }
        return Some("Intel");
    }
    Some("Generic")
}

/// `GpuDriverService.IsExostenzaCompatible`: the helper this application offers
/// is a GeForce RTX installer, and offering it to another card is a download and
/// an install the hardware cannot take, so the answer has to be fail-closed.
/// The vendor is an ignore-case equality and the model token is three units,
/// both against an ASCII needle, so an accented device name is answered rather
/// than declined - it matches in neither engine.
pub(crate) fn gpu_supports_exostenza(vendor: &[u16], name: &[u16]) -> bool {
    equals_ascii_literal(vendor, EXOSTENZA_VENDOR) == Some(true)
        && contains_ascii_literal(name, EXOSTENZA_MODEL)
}

/// `(?im)^\s*hypervisorlaunchtype\s+Off\s*$`, the verdict the `sys.hypervisor`
/// tweak reads out of `bcdedit /enum {current}`.
pub(crate) fn hypervisor_launch_off(units: &[u16]) -> Option<bool> {
    if !characters_are_provable(units) || !terminators_are_provable(units) {
        return None;
    }
    Some(flag_line(units, "hypervisorlaunchtype", &["Off"]))
}

/// `(?im)^\s*disabledynamictick\s+Yes\s*$` or the `useplatformclock` line with
/// any of its four values, which is how repair diagnostics reports a BCD timer
/// override.
pub(crate) fn bcd_timer_override(units: &[u16]) -> Option<bool> {
    if !characters_are_provable(units) || !terminators_are_provable(units) {
        return None;
    }
    Some(
        flag_line(units, "disabledynamictick", &["Yes"])
            || flag_line(units, "useplatformclock", &PLATFORM_CLOCK_VALUES),
    )
}

/// `(?im)(teredo|isatap|6to4|privacy|temporary|randomize).*?(disabled|zakáz|vypnut)`,
/// the IPv6 transition state repair diagnostics asks `netsh` about.
pub(crate) fn ipv6_transition_disabled(units: &[u16]) -> Option<bool> {
    if !characters_are_provable(units) {
        return None;
    }
    Some(transition_line(units))
}

/// `Regex.Matches(html, @"drive\.google\.com/file/d/([A-Za-z0-9_-]+)",
/// RegexOptions.IgnoreCase)` read as `.Distinct()`, one identifier per row.
///
/// The character class an identifier is built from excludes tab, newline and
/// NUL, so a row needs no escaping, and the row order is the order of first
/// appearance - the order the download loop tries them in.
pub(crate) fn google_drive_file_ids(units: &[u16]) -> Option<String> {
    use std::fmt::Write;
    if !characters_are_provable(units) {
        return None;
    }
    let mut rows = String::new();
    let mut seen: Vec<String> = Vec::new();
    let mut at = 0;
    while at < units.len() {
        let Some(link_end) = literal(units, at, "drive.google.com/file/d/") else {
            at += 1;
            continue;
        };
        let mut identifier_end = link_end;
        while units
            .get(identifier_end)
            .is_some_and(|&unit| is_file_identifier(unit))
        {
            identifier_end += 1;
        }
        if identifier_end == link_end {
            at += 1;
            continue;
        }
        let identifier = String::from_utf16_lossy(&units[link_end..identifier_end]);
        if !seen.contains(&identifier) {
            let _ = writeln!(rows, "{identifier}");
            seen.push(identifier);
        }
        at = identifier_end;
    }
    Some(rows)
}

/// One unit of `[A-Za-z0-9_-]`.
pub(crate) fn is_file_identifier(unit: u16) -> bool {
    is_ascii_alphanumeric(unit) || matches!(unit, UNDERSCORE | HYPHEN)
}

pub(crate) fn make_absolute_guru3d(units: &[u16]) -> Option<String> {
    if units.iter().any(|&unit| unit > 0x7f) {
        return None;
    }
    let href = String::from_utf16(units).ok()?;
    if href
        .get(..4)
        .is_some_and(|prefix| prefix.eq_ignore_ascii_case("http"))
    {
        return Some(href);
    }
    Some(format!(
        "https://forums.guru3d.com{}{}",
        if href.starts_with('/') { "" } else { "/" },
        href
    ))
}

pub(crate) fn normalize_nvidia_version(units: &[u16]) -> Option<String> {
    if units.iter().any(|&unit| unit > 0x7f) {
        return None;
    }
    let digits: Vec<u8> = units
        .iter()
        .copied()
        .filter(|&unit| is_ascii_digit(unit))
        .map(|unit| unit as u8)
        .collect();
    let tail = digits.get(digits.len().checked_sub(5)?..)?;
    Some(format!(
        "{}{}{}.{}{}",
        tail[0] as char, tail[1] as char, tail[2] as char, tail[3] as char, tail[4] as char
    ))
}

/// `Regex.Replace(source, @"[^A-Za-z0-9_-]+", "_")`, the cache-name sanitiser.
///
/// The class is ASCII on both sides and every run collapses to one underscore,
/// so there is nothing here the two engines could disagree about.
pub(crate) fn sanitize_release_source(units: &[u16]) -> String {
    let mut kept: Vec<u16> = Vec::with_capacity(units.len());
    let mut index = 0usize;
    while index < units.len() {
        if is_file_identifier(units[index]) {
            kept.push(units[index]);
            index += 1;
            continue;
        }
        let run_end = units[index..]
            .iter()
            .position(|&unit| is_file_identifier(unit))
            .map_or(units.len(), |next| index + next);
        kept.push(UNDERSCORE);
        index = run_end;
    }
    String::from_utf16_lossy(&kept)
}
