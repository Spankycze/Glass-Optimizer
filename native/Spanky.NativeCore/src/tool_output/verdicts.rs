//! The yes/no rules: the verdict a `bcdedit` or `netsh` line carries, and the
//! CPU and GPU names the caller branches on.

use super::provability::{
    characters_are_provable, fold_and_digit_are_provable, terminators_are_provable,
};
use super::text::{
    at_line_start, contains_ascii_literal, contains_ignore_case, equals_ascii_literal,
    equals_ordinal, is_ascii_digit, literal, space_run, space_to_line_end,
};
use super::{DIGIT_1, HYPHEN, LINE_FEED};

const DIGIT_2: u16 = 0x0032;
const DIGIT_3: u16 = 0x0033;
const DIGIT_5: u16 = 0x0035;
const DIGIT_7: u16 = 0x0037;
const DIGIT_8: u16 = 0x0038;
const DIGIT_9: u16 = 0x0039;

/// One value per alternation branch, in the order the managed pattern lists them.
pub(super) const PLATFORM_CLOCK_VALUES: [&str; 4] = ["Yes", "True", "No", "False"];
const TRANSITION_KEYWORDS: [&str; 6] = [
    "teredo",
    "isatap",
    "6to4",
    "privacy",
    "temporary",
    "randomize",
];
const TRANSITION_DISABLED: [&str; 3] = ["disabled", "zakáz", "vypnut"];
const FAMILY_DIGITS: [u16; 4] = [DIGIT_3, DIGIT_5, DIGIT_7, DIGIT_9];
const RYZEN_CURRENT: [u16; 3] = [DIGIT_7, DIGIT_8, DIGIT_9];
const RYZEN_PREVIOUS: [u16; 2] = [DIGIT_3, DIGIT_5];
/// `GpuDriverService.IsExostenzaCompatible`, both needles.
const EXOSTENZA_VENDOR: &str = "NVIDIA";
const EXOSTENZA_MODEL: &str = "RTX";

/// `(?im)^\s*<name>\s+<value>\s*$` for one value or any of a fixed set.
fn flag_line(units: &[u16], name: &str, values: &[&str]) -> bool {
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
fn transition_line(units: &[u16]) -> bool {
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
fn ryzen_generation(units: &[u16], hundreds: &[u16]) -> bool {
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
fn intel_hybrid_generation(units: &[u16]) -> bool {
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
pub fn cpu_architecture(cpu: &[u16], vendor: &[u16]) -> Option<&'static str> {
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
pub fn gpu_supports_exostenza(vendor: &[u16], name: &[u16]) -> bool {
    equals_ascii_literal(vendor, EXOSTENZA_VENDOR) == Some(true)
        && contains_ascii_literal(name, EXOSTENZA_MODEL)
}

/// `(?im)^\s*hypervisorlaunchtype\s+Off\s*$`, the verdict the `sys.hypervisor`
/// tweak reads out of `bcdedit /enum {current}`.
pub fn hypervisor_launch_off(units: &[u16]) -> Option<bool> {
    if !characters_are_provable(units) || !terminators_are_provable(units) {
        return None;
    }
    Some(flag_line(units, "hypervisorlaunchtype", &["Off"]))
}

/// `(?im)^\s*disabledynamictick\s+Yes\s*$` or the `useplatformclock` line with
/// any of its four values, which is how repair diagnostics reports a BCD timer
/// override.
pub fn bcd_timer_override(units: &[u16]) -> Option<bool> {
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
pub fn ipv6_transition_disabled(units: &[u16]) -> Option<bool> {
    if !characters_are_provable(units) {
        return None;
    }
    Some(transition_line(units))
}
