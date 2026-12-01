//! Decides what a command-line tool already said.
//!
//! `bcdedit`, `netsh`, a Guru3D thread page and WMI hand over text, and managed
//! code asks that text a yes/no question with a regular expression. The question
//! is a fixed rule, the text is already in the caller's hand, and the answer is
//! a verdict the caller branches on - so the rule belongs beside the reader that
//! produced the text rather than in a pattern string compiled at the call site.
//!
//! Each function reproduces the .NET expression it was ported from over the
//! UTF-16 units a managed string is made of, and refuses (`None`) wherever the
//! two engines could disagree:
//!
//! * `^` and `$` are only trusted on LF and CRLF, so a lone CR, U+0085, U+2028
//!   or U+2029 anywhere in the text is a refusal.
//! * ignore-case is modelled per unit as an upper case, so a unit whose lower
//!   case is a sequence, whose two cases disagree about being an ASCII letter,
//!   or that is a surrogate unit is a refusal.
//! * `\d` counts every Unicode decimal digit, so a non-ASCII digit is a
//!   refusal.

use crate::upgrade_table::{fold_unit, is_space};
use crate::word_class::is_word_boundary;

const LINE_FEED: u16 = 0x000A;
const CARRIAGE_RETURN: u16 = 0x000D;
const DIGIT_0: u16 = 0x0030;
const DIGIT_1: u16 = 0x0031;
const DIGIT_2: u16 = 0x0032;
const DIGIT_3: u16 = 0x0033;
const DIGIT_5: u16 = 0x0035;
const DIGIT_7: u16 = 0x0037;
const DIGIT_8: u16 = 0x0038;
const DIGIT_9: u16 = 0x0039;
const HYPHEN: u16 = 0x002D;
const UNDERSCORE: u16 = 0x005F;

/// One value per alternation branch, in the order the managed pattern lists them.
const PLATFORM_CLOCK_VALUES: [&str; 4] = ["Yes", "True", "No", "False"];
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

pub(crate) fn is_ascii_digit(unit: u16) -> bool {
    (DIGIT_0..DIGIT_0 + 10).contains(&unit)
}

pub(crate) fn is_ascii_letter(unit: u16) -> bool {
    matches!(unit, 0x0041..=0x005A | 0x0061..=0x007A)
}

fn is_ascii_alphanumeric(unit: u16) -> bool {
    is_ascii_digit(unit) || is_ascii_letter(unit)
}

/// `RegexOptions.Multiline` `^`: the start of the text, or the unit after LF.
fn at_line_start(units: &[u16], at: usize) -> bool {
    at == 0 || units[at - 1] == LINE_FEED
}

/// The unit after the whitespace run that starts at `at`.
fn space_run(units: &[u16], at: usize) -> usize {
    let mut index = at;
    while index < units.len() && is_space(units[index]) {
        index += 1;
    }
    index
}

/// `\s*$`: some stopping point of the whitespace run is the end of the text or
/// sits immediately before an LF.
fn space_to_line_end(units: &[u16], at: usize) -> bool {
    let end = space_run(units, at);
    end == units.len() || units[at..end].contains(&LINE_FEED)
}

/// A case-insensitive literal, answered by the unit it matched through.
pub(crate) fn literal(units: &[u16], at: usize, needle: &str) -> Option<usize> {
    let mut index = at;
    for wanted in needle.encode_utf16().map(fold_unit) {
        match units.get(index) {
            Some(&here) if fold_unit(here) == wanted => index += 1,
            _ => return None,
        }
    }
    Some(index)
}

/// `String.Contains(value, StringComparison.OrdinalIgnoreCase)`.
pub(crate) fn contains_ignore_case(units: &[u16], needle: &str) -> bool {
    const STACK_NEEDLE_UNITS: usize = 64;
    let length = needle.encode_utf16().count();
    if length == 0 {
        return true;
    }
    if units.len() < length {
        return false;
    }
    if length <= STACK_NEEDLE_UNITS {
        let mut wanted = [0u16; STACK_NEEDLE_UNITS];
        for (slot, unit) in wanted[..length].iter_mut().zip(needle.encode_utf16()) {
            *slot = fold_unit(unit);
        }
        return units.windows(length).any(|window| {
            window
                .iter()
                .copied()
                .zip(wanted[..length].iter().copied())
                .all(|(here, want)| fold_unit(here) == want)
        });
    }
    let wanted: Vec<u16> = needle.encode_utf16().map(fold_unit).collect();
    units.windows(length).any(|window| {
        window
            .iter()
            .copied()
            .zip(wanted.iter().copied())
            .all(|(here, want)| fold_unit(here) == want)
    })
}

/// `String.Equals(text, StringComparison.Ordinal)`.
fn equals_ordinal(units: &[u16], text: &str) -> bool {
    units.iter().copied().eq(text.encode_utf16())
}

/// Every unit is below U+0080. Managed rules that switch on this - an ASCII
/// fast path beside a `ToLowerInvariant` path - must be reproduced per branch,
/// because the two branches are not the same predicate.
pub(crate) fn all_ascii(units: &[u16]) -> bool {
    units.iter().all(|&unit| unit < 0x0080)
}

/// `String.Equals(text, StringComparison.OrdinalIgnoreCase)`, one unit at a
/// time, which is how a managed set built with that comparer answers membership.
pub(crate) fn equals_ignore_case(units: &[u16], text: &str) -> bool {
    const STACK_TEXT_UNITS: usize = 64;
    let length = text.encode_utf16().count();
    if units.len() != length {
        return false;
    }
    if length <= STACK_TEXT_UNITS {
        let mut wanted = [0u16; STACK_TEXT_UNITS];
        for (slot, unit) in wanted[..length].iter_mut().zip(text.encode_utf16()) {
            *slot = fold_unit(unit);
        }
        return units
            .iter()
            .copied()
            .zip(wanted[..length].iter().copied())
            .all(|(here, want)| fold_unit(here) == want);
    }
    let wanted: Vec<u16> = text.encode_utf16().map(fold_unit).collect();
    units
        .iter()
        .copied()
        .zip(wanted.iter().copied())
        .all(|(here, want)| fold_unit(here) == want)
}

/// The upper case of an ASCII unit, and `None` for every unit at or above
/// U+0080.
///
/// This is the shape an ignore-case compare has when the *needle* is ASCII,
/// which is the case for every table rule the core answers rather than declines:
/// the running runtime does not fold a unit outside ASCII onto an ASCII letter.
/// `string.Equals` and `IndexOf` with `OrdinalIgnoreCase`, and `Regex` with
/// `IgnoreCase`, all answer `false` for U+0131, U+017F, U+212A, U+212F, U+00DF
/// and U+00E9 against their ASCII letters, on the legacy and the ICU engine
/// alike, and a sweep of the whole BMP against the needles these tables name
/// found no unit that matches in one engine and not the other. `None` is
/// therefore not a refusal but the answer `false` for that position, which is
/// what the managed comparison gives too - while `fold_unit` above would read a
/// dotless i as an `I` and open a gate the caller would have closed.
pub(crate) fn ascii_fold(unit: u16) -> Option<u16> {
    if unit >= 0x0080 {
        return None;
    }
    Some(if (0x0061..=0x007A).contains(&unit) {
        unit - 0x20
    } else {
        unit
    })
}

/// A needle read from text the caller supplied, upper-cased - or `None`, which
/// is the only case the ASCII rule above cannot answer for both engines because
/// the needle itself reaches outside ASCII.
pub(crate) fn ascii_needle(units: &[u16]) -> Option<Vec<u16>> {
    units.iter().map(|&unit| ascii_fold(unit)).collect()
}

/// The same for a literal this file names. `None` says the literal is not
/// ASCII, which is a mistake in this file rather than an input, and every
/// caller declines instead of answering `true` for a needle it cannot read.
pub(crate) fn ascii_needle_of(text: &str) -> Option<Vec<u16>> {
    if !text.is_ascii() {
        return None;
    }
    Some(
        text.bytes()
            .map(|unit| u16::from(unit.to_ascii_uppercase()))
            .collect(),
    )
}

/// `ascii_needle_of` for a literal the rule names, where a needle outside ASCII
/// would be a mistake in this file: it comes back empty, which no text matches,
/// so the rule closes rather than opens.
pub(crate) fn ascii_word(literal: &str) -> Vec<u16> {
    ascii_needle_of(literal).unwrap_or_default()
}

/// Does the window starting at `at` read as the needle, ignore-case?
pub(crate) fn matches_ascii_at(text: &[u16], at: usize, needle: &[u16]) -> bool {
    at <= text.len()
        && needle.len() <= text.len() - at
        && text[at..at + needle.len()]
            .iter()
            .zip(needle.iter())
            .all(|(&here, &want)| ascii_fold(here) == Some(want))
}

/// `String.Equals(text, OrdinalIgnoreCase)` for a needle `ascii_needle` made.
///
/// An empty needle is no match: the managed `Equals("", "")` is true, but the
/// only way this file hands over an empty needle is a literal that reached
/// outside ASCII, and no gate may open on a mistake in this file.
pub(crate) fn equals_ascii(units: &[u16], needle: &[u16]) -> bool {
    !needle.is_empty() && units.len() == needle.len() && matches_ascii_at(units, 0, needle)
}

/// `String.Contains(needle, OrdinalIgnoreCase)` for the same needle, with the
/// same refusal: an empty needle matches nothing rather than everything.
pub(crate) fn contains_ascii(text: &[u16], needle: &[u16]) -> bool {
    !needle.is_empty()
        && text.len() >= needle.len()
        && (0..=text.len() - needle.len()).any(|at| matches_ascii_at(text, at, needle))
}

/// `Regex.IsMatch` or `string.Equals` against an ASCII literal, where the
/// literal's own spelling is the thing being checked.
pub(crate) fn equals_ascii_literal(units: &[u16], literal: &str) -> Option<bool> {
    if !literal.is_ascii() {
        return None;
    }
    Some(
        !literal.is_empty()
            && units.len() == literal.len()
            && units.iter().zip(literal.bytes()).all(|(&unit, expected)| {
                ascii_fold(unit) == Some(u16::from(expected.to_ascii_uppercase()))
            }),
    )
}

/// One ASCII literal window, without folding the literal into an owned needle.
pub(crate) fn matches_ascii_literal_at(text: &[u16], at: usize, literal: &str) -> bool {
    if literal.is_empty() || !literal.is_ascii() || at > text.len() {
        return false;
    }
    literal.len() <= text.len() - at
        && text[at..at + literal.len()]
            .iter()
            .zip(literal.bytes())
            .all(|(&unit, expected)| {
                ascii_fold(unit) == Some(u16::from(expected.to_ascii_uppercase()))
            })
}

/// `String.Contains` against an ASCII literal, with the same empty-needle
/// refusal as `contains_ascii`.
pub(crate) fn contains_ascii_literal(text: &[u16], literal: &str) -> bool {
    const STACK_LITERAL_UNITS: usize = 64;
    if literal.is_empty() || !literal.is_ascii() {
        return false;
    }
    if literal.len() <= STACK_LITERAL_UNITS {
        let mut needle = [0u16; STACK_LITERAL_UNITS];
        for (slot, unit) in needle[..literal.len()].iter_mut().zip(literal.bytes()) {
            *slot = u16::from(unit.to_ascii_uppercase());
        }
        return contains_ascii(text, &needle[..literal.len()]);
    }
    ascii_needle_of(literal).is_some_and(|needle| contains_ascii(text, &needle))
}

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

/// A non-ASCII unit whose upper and lower case models could answer an
/// ignore-case match differently, which is where .NET's `IgnoreCase` and a
/// per-unit fold part. A surrogate unit is one of them: `Regex` compares the
/// units it holds, while only a scalar fold would see the character behind them.
fn fold_is_uncertain(unit: u16) -> bool {
    if unit < 0x0080 {
        return false;
    }
    if (0xD800..=0xDFFF).contains(&unit) {
        return true;
    }
    let Some(character) = char::from_u32(u32::from(unit)) else {
        return true;
    };
    let upper = fold_unit(unit);
    let mut lower = character.to_lowercase();
    let (Some(first), None) = (lower.next(), lower.next()) else {
        return true;
    };
    let lower_fits_one_unit = u32::from(first) <= u32::from(u16::MAX);
    let lower_unit = first as u16;
    let upper_is_ascii_letter = is_ascii_letter(upper);
    let lower_is_ascii_letter = lower_fits_one_unit && is_ascii_letter(lower_unit);
    upper_is_ascii_letter != lower_is_ascii_letter
        || (upper_is_ascii_letter && (!lower_fits_one_unit || lower_unit != upper))
}

/// `\d` counts Unicode decimal digits, so a non-ASCII digit changes how many
/// units a `{3}` needs.
fn digit_is_uncertain(unit: u16) -> bool {
    if unit < 0x0080 || (0xD800..=0xDFFF).contains(&unit) {
        return false;
    }
    char::from_u32(u32::from(unit)).is_some_and(|character| character.is_numeric())
}

pub(crate) fn characters_are_provable(units: &[u16]) -> bool {
    !units.iter().any(|&unit| fold_is_uncertain(unit))
}

/// The two per-unit guards a text capture needs, walked in one pass: an ASCII
/// unit answers certain for both lookups, so a scan of mostly-ASCII text costs
/// one branch per unit instead of two passes over it.
pub(crate) fn fold_and_digit_are_provable(units: &[u16]) -> bool {
    units
        .iter()
        .all(|&unit| !fold_is_uncertain(unit) && !digit_is_uncertain(unit))
}

/// The line terminators `^` and `$` are known to split on here; any other one
/// would have to be measured before the anchors could be trusted.
fn terminators_are_provable(units: &[u16]) -> bool {
    let mut index = 0;
    while index < units.len() {
        match units[index] {
            CARRIAGE_RETURN => {
                if units.get(index + 1) != Some(&LINE_FEED) {
                    return false;
                }
                index += 2;
            }
            0x0085 | 0x2028 | 0x2029 => return false,
            _ => index += 1,
        }
    }
    true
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

/// `Regex.Matches(html, @"drive\.google\.com/file/d/([A-Za-z0-9_-]+)",
/// RegexOptions.IgnoreCase)` read as `.Distinct()`, one identifier per row.
///
/// The character class an identifier is built from excludes tab, newline and
/// NUL, so a row needs no escaping, and the row order is the order of first
/// appearance - the order the download loop tries them in.
pub fn google_drive_file_ids(units: &[u16]) -> Option<String> {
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
fn is_file_identifier(unit: u16) -> bool {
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
pub fn sanitize_release_source(units: &[u16]) -> String {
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

/// The rule `spanky_read_tool_text_capture_utf8` is asked for. Each of these
/// replaces one managed `Regex.Match` over text a tool or the app itself wrote.
pub(crate) const CAPTURE_TRIM_NOTIFY: u32 = 1;
pub(crate) const CAPTURE_LAST_ACCESS: u32 = 2;

pub(crate) const EQUALS: u16 = 0x003D;

/// The unit after the digits that start at `at`. `\d` is the Unicode decimal
/// class, and a text carrying one of those outside ASCII is refused before the
/// scan, so here the class is the ten ASCII digits.
fn digit_run(units: &[u16], at: usize) -> usize {
    let mut index = at;
    while index < units.len() && is_ascii_digit(units[index]) {
        index += 1;
    }
    index
}

/// The units a capture group would have been given. The provability guards run
/// before every scan in this file, so no surrogate reaches here and the
/// conversion has nothing to replace.
fn capture(units: &[u16], from: usize, to: usize) -> String {
    String::from_utf16_lossy(&units[from..to])
}

/// `\bNTFS\s+DisableDeleteNotify\s*=\s*([01])\b`: the one digit the TRIM parser
/// reads out of `fsutil behavior query DisableDeleteNotify`.
///
/// `Some(String::new())` is the verdict "this output names no NTFS line", which
/// is what the managed match answers for `ReFS DisableDeleteNotify = 0`; the
/// caller turns the digit itself into the yes-or-no answer.
pub fn ntfs_trim_notify(units: &[u16]) -> Option<String> {
    if !fold_and_digit_are_provable(units) {
        return None;
    }
    let mut start = 0usize;
    while start < units.len() {
        if !is_word_boundary(units, start) {
            start += 1;
            continue;
        }
        let Some(after_name) = literal(units, start, "ntfs") else {
            start += 1;
            continue;
        };
        let gap = space_run(units, after_name);
        // `\s+` needs the whitespace run to hold at least one unit.
        if gap == after_name {
            start += 1;
            continue;
        }
        let Some(after_label) = literal(units, gap, "disabledeletenotify") else {
            start += 1;
            continue;
        };
        let around_equals = space_run(units, after_label);
        if units.get(around_equals) != Some(&EQUALS) {
            start += 1;
            continue;
        }
        let digit = space_run(units, around_equals + 1);
        let holds = matches!(units.get(digit), Some(&DIGIT_0) | Some(&DIGIT_1));
        if holds && is_word_boundary(units, digit + 1) {
            return Some(capture(units, digit, digit + 1));
        }
        start += 1;
    }
    Some(String::new())
}

/// `label` followed by `\s*`, one separator, `\s*` and `(\d+)`, IgnoreCase: the
/// digit run `fsutil` writes after the setting it names. The caller still hands
/// the run to `int.TryParse`, so an oversized or unknown number stays unknown.
pub fn label_digits(units: &[u16], label: &str, separator: u16) -> Option<String> {
    if !fold_and_digit_are_provable(units) {
        return None;
    }
    let mut start = 0usize;
    while start < units.len() {
        let Some(after_label) = literal(units, start, label) else {
            start += 1;
            continue;
        };
        let around_separator = space_run(units, after_label);
        if units.get(around_separator) != Some(&separator) {
            start += 1;
            continue;
        }
        let digits = space_run(units, around_separator + 1);
        let end = digit_run(units, digits);
        if end > digits {
            return Some(capture(units, digits, end));
        }
        start += 1;
    }
    Some(String::new())
}

/// `^/setacvalueindex\s+\S+\s+(\S+)\s+(\S+)\s+(-?\d+)\s*$`, IgnoreCase: the
/// subgroup, setting and value of the power argument the app itself wrote, as
/// one tab-separated row. The value stays text for the caller's `int.TryParse`.
pub fn set_ac_value_args(units: &[u16]) -> Option<String> {
    if !fold_and_digit_are_provable(units) {
        return None;
    }
    let answer = || Some(String::new());
    let Some(after_verb) = literal(units, 0, "/setacvalueindex") else {
        return answer();
    };
    // Every separator is `\s+` and every field `\S+`, so the split is unique:
    // neither can give a unit to the other and no backtracking has a choice.
    let mut at = after_verb;
    let mut fields = [(0usize, 0usize); 4];
    for field in fields.iter_mut() {
        let gap = space_run(units, at);
        if gap == at {
            return answer();
        }
        let mut end = gap;
        while end < units.len() && !is_space(units[end]) {
            end += 1;
        }
        if end == gap {
            return answer();
        }
        *field = (gap, end);
        at = end;
    }
    if space_run(units, at) != units.len() {
        return answer();
    }
    let (value, value_end) = fields[3];
    let after_sign = usize::from(units[value] == HYPHEN);
    let digits = digit_run(units, value + after_sign);
    if digits == value + after_sign || digits != value_end {
        return answer();
    }
    // One buffer for the whole row: three fields copied straight from the text
    // instead of three Strings and a formatted row, which cost four allocations
    // on a call the caller makes once per parsed line.
    let mut row = String::with_capacity(units.len() + 3);
    for (index, (start, end)) in fields[1..].iter().enumerate() {
        row.extend(
            char::decode_utf16(units[*start..*end].iter().copied())
                .map(|decoded| decoded.unwrap_or(char::REPLACEMENT_CHARACTER)),
        );
        row.push(if index == 2 { '\n' } else { '\t' });
    }
    Some(row)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn units(text: impl AsRef<str>) -> Vec<u16> {
        text.as_ref().encode_utf16().collect()
    }

    #[test]
    fn one_pass_answers_what_the_separate_passes_answered() {
        for text in [
            "plain ascii line\r\n",
            "\u{0130}st",
            "a\u{0660}b",
            "lone \r carriage",
            "a\u{2028}b",
            "\u{0085}",
            "\u{1F600}",
        ] {
            let code_units = units(text);
            let fold = !code_units.iter().any(|&unit| fold_is_uncertain(unit));
            let digit = !code_units.iter().any(|&unit| digit_is_uncertain(unit));
            assert_eq!(
                fold && digit,
                fold_and_digit_are_provable(&code_units),
                "{text:?}"
            );
        }
    }

    #[test]
    fn a_bcd_line_is_a_verdict_only_on_its_own_line() {
        let off = units("Identifikátor objektu BCD: {current}\nhypervisorlaunchtype    Off\n");
        assert_eq!(hypervisor_launch_off(&off), Some(true));
        assert_eq!(
            hypervisor_launch_off(&units("hypervisorlaunchtype    Auto")),
            Some(false)
        );
        let glued = units("hypervisorlaunchtype    Off  hypervisorlaunchtype Auto");
        assert_eq!(hypervisor_launch_off(&glued), Some(false));
        assert_eq!(
            hypervisor_launch_off(&units("hypervisorlaunchtype Off extra")),
            Some(false)
        );
    }

    #[test]
    fn whitespace_and_crlf_around_a_flag_value_still_count() {
        assert_eq!(
            bcd_timer_override(&units("description X\r\nuseplatformclock    Yes")),
            Some(true)
        );
        assert_eq!(
            bcd_timer_override(&units("disabledynamictick\n\tYes")),
            Some(true)
        );
        for value in PLATFORM_CLOCK_VALUES {
            let line = format!("useplatformclock   {value}");
            assert_eq!(bcd_timer_override(&units(line)), Some(true), "{value}");
        }
    }

    #[test]
    fn an_unprovable_line_terminator_is_no_verdict() {
        assert_eq!(
            hypervisor_launch_off(&units("hypervisorlaunchtype\rOff")),
            None
        );
        assert_eq!(
            hypervisor_launch_off(&units("hypervisorlaunchtype Off\u{2028}")),
            None
        );
        assert_eq!(
            bcd_timer_override(&units("disabledynamictick Yes\u{85}")),
            None
        );
    }

    #[test]
    fn a_transition_keyword_and_a_disable_word_share_one_line() {
        let text = units("interface 6to4   disabled\r\nteredo  status : enabled");
        assert_eq!(ipv6_transition_disabled(&text), Some(true));
        assert_eq!(
            ipv6_transition_disabled(&units("teredo status: disabled")),
            Some(true)
        );
        assert_eq!(
            ipv6_transition_disabled(&units("teredo\ndisabled")),
            Some(false)
        );
        assert_eq!(
            ipv6_transition_disabled(&units("privacy Extensions: temporary")),
            Some(false)
        );
        assert_eq!(
            ipv6_transition_disabled(&units("isatap  stav : Zakázáno")),
            Some(true)
        );
    }

    #[test]
    fn drive_identifiers_keep_first_appearance_and_drop_duplicates() {
        let html = units(
            "<a href=\"https://drive.google.com/file/d/1Ab-C_d9/view?x=1\">a</a>\
             <a href=\"https://DRIVE.GOOGLE.COM/FILE/D/1Ab-C_d9/view\">b</a>\
             <a href=\"https://drive.google.com/file/d/2Zw/view\">c</a>\
             <a href=\"https://drive.google.com/file/d/\">empty</a>",
        );
        assert_eq!(
            google_drive_file_ids(&html).as_deref(),
            Some("1Ab-C_d9\n2Zw\n")
        );
        assert_eq!(
            google_drive_file_ids(&units("no links here")).as_deref(),
            Some("")
        );
    }

    #[test]
    fn the_cpu_name_selects_the_architecture_label() {
        let amd_new = units("AMD Ryzen 7 7800X3D 8-Core Processor");
        assert_eq!(
            cpu_architecture(&amd_new, &units("AMD")),
            Some("AMD Ryzen 7000/9000")
        );
        let amd_nine = units("AMD Ryzen 9 9950X 16-Core Processor");
        assert_eq!(
            cpu_architecture(&amd_nine, &units("AMD")),
            Some("AMD Ryzen 7000/9000")
        );
        let amd_old = units("AMD Ryzen 5 5600X 6-Core Processor");
        assert_eq!(
            cpu_architecture(&amd_old, &units("AMD")),
            Some("AMD Ryzen 3000/5000")
        );
        let threadripper = units("AMD Ryzen Threadripper 3970X 32-Core Processor");
        assert_eq!(cpu_architecture(&threadripper, &units("AMD")), Some("AMD"));
        let intel_new = units("12th Gen Intel Core i7-12700K");
        assert_eq!(
            cpu_architecture(&intel_new, &units("Intel")),
            Some("Intel Hybrid")
        );
        let ultra = units("Intel Core Ultra 7 155H");
        assert_eq!(
            cpu_architecture(&ultra, &units("Intel")),
            Some("Intel Hybrid")
        );
        let intel_old = units("Intel Core i5-8400 CPU");
        assert_eq!(cpu_architecture(&intel_old, &units("Intel")), Some("Intel"));
        assert_eq!(
            cpu_architecture(&units("VIA C3"), &units("VIA")),
            Some("Generic")
        );
        assert_eq!(
            cpu_architecture(&units("amd ryzen 7 7700"), &units("amd")),
            Some("Generic")
        );
    }

    #[test]
    fn a_name_the_case_or_digit_model_cannot_answer_is_no_verdict() {
        let expanded = units("AMD Ryzen 7 780\u{130}0");
        assert_eq!(cpu_architecture(&expanded, &units("AMD")), None);
        let arabic_digit = units("Ryzen 7 7\u{660}00");
        assert_eq!(cpu_architecture(&arabic_digit, &units("AMD")), None);
        let mut half = units("Ryzen 7 7800");
        half.push(0xD800);
        half.extend("\u{430}X".encode_utf16());
        assert_eq!(cpu_architecture(&half, &units("AMD")), None);
    }

    #[test]
    fn every_run_outside_the_cache_name_class_collapses_to_one_underscore() {
        assert_eq!(
            crate::spanky_gpu_version_newer(1, 2, 0, -1, 1, 2, -1, -1),
            1
        );
        assert_eq!(
            crate::spanky_gpu_version_newer(1, 2, -1, -1, 1, 2, 0, -1),
            0
        );
        assert_eq!(crate::spanky_gpu_version_newer(1, 2, 3, 4, 1, 2, 3, 4), 0);
        let version: Vec<u16> = "31.0.15.5123 ".encode_utf16().collect();
        let href: Vec<u16> = "/post-1 ".encode_utf16().collect();
        let non_ascii: Vec<u16> = "ž ".encode_utf16().collect();
        let mut buffer = [0u8; 64];
        // SAFETY: Inputs are terminated and buffer remains writable and unaliased.
        unsafe {
            assert_eq!(
                crate::spanky_normalize_nvidia_version_utf8(
                    version.as_ptr(),
                    std::ptr::null_mut(),
                    0
                ),
                -7
            );
            assert_eq!(
                crate::spanky_normalize_nvidia_version_utf8(
                    version.as_ptr(),
                    buffer.as_mut_ptr(),
                    buffer.len()
                ),
                6
            );
            assert_eq!(&buffer[..7], b"551.23 ");
            assert_eq!(
                crate::spanky_make_absolute_guru3d_utf8(
                    href.as_ptr(),
                    buffer.as_mut_ptr(),
                    buffer.len()
                ),
                32
            );
            assert_eq!(&buffer[..33], b"https://forums.guru3d.com/post-1 ");
            assert_eq!(
                crate::spanky_make_absolute_guru3d_utf8(
                    non_ascii.as_ptr(),
                    buffer.as_mut_ptr(),
                    buffer.len()
                ),
                -1
            );
            assert_eq!(
                crate::spanky_make_absolute_guru3d_utf8(
                    std::ptr::null(),
                    buffer.as_mut_ptr(),
                    buffer.len()
                ),
                -1
            );
        }
        assert_eq!(
            make_absolute_guru3d(&units("/post-1")).as_deref(),
            Some("https://forums.guru3d.com/post-1")
        );
        assert_eq!(
            make_absolute_guru3d(&units("post-1")).as_deref(),
            Some("https://forums.guru3d.com/post-1")
        );
        assert_eq!(
            make_absolute_guru3d(&units("HTTP://host")).as_deref(),
            Some("HTTP://host")
        );
        assert_eq!(make_absolute_guru3d(&units("ž")), None);
        assert_eq!(
            normalize_nvidia_version(&units("31.0.15.5123")).as_deref(),
            Some("551.23")
        );
        assert_eq!(normalize_nvidia_version(&units("1234")), None);
        assert_eq!(normalize_nvidia_version(&units("1234٣")), None);
        assert_eq!(sanitize_release_source(&units("winget")), "winget");
        assert_eq!(sanitize_release_source(&units("ms store")), "ms_store");
        assert_eq!(sanitize_release_source(&units("  !!  ")), "_");
        assert_eq!(sanitize_release_source(&units("a-_Z9")), "a-_Z9");
        // A surrogate half is outside the class, exactly as the managed negation
        // reads it, and the pair collapses with everything around it.
        assert_eq!(sanitize_release_source(&units("a\u{1F600}b")), "a_b");
        assert_eq!(
            sanitize_release_source(&units("Dlouhý zdroj")),
            "Dlouh_zdroj"
        );
        assert_eq!(sanitize_release_source(&units("")), "");
    }

    #[test]
    fn the_trim_line_names_ntfs_and_nothing_else() {
        let both = units("NTFS DisableDeleteNotify = 0\r\nReFS DisableDeleteNotify = 1");
        assert_eq!(ntfs_trim_notify(&both).as_deref(), Some("0"));
        let off = units("NTFS DisableDeleteNotify = 1\r\nReFS DisableDeleteNotify = 0");
        assert_eq!(ntfs_trim_notify(&off).as_deref(), Some("1"));
        // The NTFS line is what the rule looks for; a ReFS answer is no answer.
        let refs_only = units("ReFS DisableDeleteNotify = 0");
        assert_eq!(ntfs_trim_notify(&refs_only), Some(String::new()));
    }

    #[test]
    fn a_word_boundary_chooses_the_ntfs_and_the_digit() {
        // `\b` before the name: something has to make the N the start of a word.
        assert_eq!(
            ntfs_trim_notify(&units("XNTFS DisableDeleteNotify = 0")),
            Some(String::new())
        );
        assert_eq!(
            ntfs_trim_notify(&units("-NTFS DisableDeleteNotify = 0")).as_deref(),
            Some("0")
        );
        assert_eq!(
            ntfs_trim_notify(&units("\u{301}NTFS DisableDeleteNotify = 0")),
            Some(String::new()),
            "a combining mark is a word unit, so the N starts no word"
        );
        // `\b` after the digit: a digit glued to a letter is not the capture.
        assert_eq!(
            ntfs_trim_notify(&units("NTFS DisableDeleteNotify = 0x")),
            Some(String::new())
        );
        assert_eq!(
            ntfs_trim_notify(&units("NTFS DisableDeleteNotify = 0.")).as_deref(),
            Some("0")
        );
        assert_eq!(
            ntfs_trim_notify(&units("NTFS DisableDeleteNotify = 12")),
            Some(String::new()),
            "the boundary sits after the run, so `[01]` has nothing to hold"
        );
        assert_eq!(
            ntfs_trim_notify(&units("NTFS DisableDeleteNotify = 2")),
            Some(String::new()),
            "`[01]` is a class of two, not a digit"
        );
    }

    #[test]
    fn the_trim_rule_needs_a_gap_after_the_file_system_name() {
        assert_eq!(
            ntfs_trim_notify(&units("NTFSDisableDeleteNotify = 0")),
            Some(String::new())
        );
        assert_eq!(
            ntfs_trim_notify(&units("NTFS\t DisableDeleteNotify  =  0")).as_deref(),
            Some("0")
        );
    }

    #[test]
    fn an_unprovable_answer_to_the_trim_rule_is_no_answer() {
        assert_eq!(
            ntfs_trim_notify(&units("NTFS DisableDeleteNotify = \u{660}")),
            None
        );
        assert_eq!(
            ntfs_trim_notify(&units("\u{130}NTFS DisableDeleteNotify = 0")),
            None
        );
        let mut half = units("NTFS DisableDeleteNotify = 0");
        half.push(0xD800);
        assert_eq!(ntfs_trim_notify(&half), None);
    }

    #[test]
    fn a_label_and_a_separator_open_the_digit_the_tool_wrote() {
        assert_eq!(
            label_digits(&units("DisableLastAccess = 2"), "disablelastaccess", EQUALS).as_deref(),
            Some("2")
        );
        assert_eq!(
            label_digits(&units("DisableLastAccess: 2"), "disablelastaccess", EQUALS),
            Some(String::new()),
            "the rule names one separator and a space does not stand in for it"
        );
        assert_eq!(
            label_digits(
                &units("DisableLastAccess = 12x"),
                "disablelastaccess",
                EQUALS
            )
            .as_deref(),
            Some("12"),
            "there is no boundary here, so the run is what the group held"
        );
        assert_eq!(
            label_digits(
                &units("= 1\r\nDisableLastAccess = 0"),
                "disablelastaccess",
                EQUALS
            )
            .as_deref(),
            Some("0"),
            "the first label in the text wins, not the first line"
        );
    }

    #[test]
    fn a_power_argument_splits_into_the_three_fields_the_caller_wants() {
        let guid = "8a7a0e5c-1a2b-3c4d-5e6f-7a8b9c0d1e2f";
        assert_eq!(
            set_ac_value_args(&units(format!(
                "/setacvalueindex {guid} SUB_DISK DISKIDLE 0"
            )))
            .as_deref(),
            Some("SUB_DISK\tDISKIDLE\t0\n")
        );
        assert_eq!(
            set_ac_value_args(&units("/SETACVALUEINDEX scheme a\tb\t-12 \r\n")).as_deref(),
            Some("a\tb\t-12\n"),
            "the verb is read without case and any run of whitespace separates"
        );
        for text in [
            "/setdcvalueindex a b c 5",
            "/setacvalueindex a b 5",
            "/setacvalueindex a b c 5 x",
            "/setacvalueindex a b c x",
            "/setacvalueindex a b c 5x",
            "/setacvalueindex a b c -",
            "/setacvalueindexabc b c 5",
        ] {
            assert_eq!(
                set_ac_value_args(&units(text)),
                Some(String::new()),
                "{text}"
            );
        }
        assert_eq!(set_ac_value_args(&units("a\u{660}")), None);
    }

    #[test]
    fn a_word_boundary_holds_at_the_ends_of_the_text() {
        let one = units("a");
        assert!(is_word_boundary(&one, 0));
        assert!(is_word_boundary(&one, 1));
        assert!(!is_word_boundary(&one, 2));
        let space = units(" ");
        assert!(!is_word_boundary(&space, 0));
        assert!(!is_word_boundary(&space, 1));
    }

    #[test]
    fn an_ascii_needle_is_only_matched_by_an_ascii_unit() {
        // The measured half of the ASCII family: the running comparer reads a
        // dotless i, a long s, the Kelvin and the script-l signs as themselves,
        // so the fold that would open a gate is the one these rules refuse.
        for unit in [
            0x0131u16, 0x017F, 0x212A, 0x212F, 0x00DF, 0x00E9, 0xD83D, 0xDE00,
        ] {
            assert_eq!(ascii_fold(unit), None, "folded U+{unit:04X}");
        }
        assert_eq!(ascii_fold(u16::from(b'i')), Some(u16::from(b'I')));
        assert_eq!(ascii_fold(u16::from(b'I')), Some(u16::from(b'I')));
        assert_eq!(ascii_fold(u16::from(b'7')), Some(u16::from(b'7')));
        assert_eq!(ascii_fold(u16::from(b'.')), Some(u16::from(b'.')));
        assert_eq!(ascii_needle(&units("Disc\u{00F3}rd")), None);
        assert_eq!(
            ascii_needle(&units("Discord")),
            Some("DISCORD".encode_utf16().collect::<Vec<u16>>())
        );
        // A literal outside ASCII is a mistake in this file, and the needle it
        // makes matches nothing rather than everything.
        assert!(ascii_word("\u{00F3}").is_empty());
        assert!(!contains_ascii(&units("anything"), &ascii_word("\u{00F3}")));
    }

    #[test]
    fn the_windows_a_single_unit_needle_has() {
        let dot = ascii_word(".");
        assert!(matches_ascii_at(&units("a.b"), 1, &dot));
        assert!(!matches_ascii_at(&units("a.b"), 0, &dot));
        assert!(!matches_ascii_at(&units("a"), 1, &dot));
        assert!(!matches_ascii_at(&units("a"), 2, &dot));
        assert!(matches_ascii_at(&units("a"), 1, &[]));
        assert!(contains_ascii(&units("a.b.c"), &dot));
        assert!(!contains_ascii(&units("abc"), &dot));
        assert!(equals_ascii(&units("a"), &ascii_word("A")));
        assert!(!equals_ascii(&units("aa"), &ascii_word("A")));
        assert!(!equals_ascii(&units(""), &[]));
        assert_eq!(
            equals_ascii_literal(&units("GITHUB-ASSET-SHA256"), "github-asset-sha256"),
            Some(true)
        );
        assert_eq!(
            equals_ascii_literal(&units("github-asset-sha256\u{0131}"), "github-asset-sha256"),
            Some(false)
        );
    }

    #[test]
    fn only_a_geforce_rtx_card_is_offered_the_driver_helper() {
        assert!(gpu_supports_exostenza(
            &units("NVIDIA"),
            &units("NVIDIA GeForce RTX 4070")
        ));
        assert!(gpu_supports_exostenza(
            &units("nvidia"),
            &units("RTX 3060 Laptop GPU")
        ));
        assert!(gpu_supports_exostenza(&units("NVIDIA"), &units("RTX")));
        // The vendor is an equality, so a name that only begins with it is not
        // the vendor the helper was built for.
        assert!(!gpu_supports_exostenza(
            &units("NVIDIA_Te"),
            &units("RTX 4070")
        ));
        assert!(!gpu_supports_exostenza(&units(""), &units("RTX 4070")));
        assert!(!gpu_supports_exostenza(
            &units("NVIDIA"),
            &units("NVIDIA GeForce GTX 1660")
        ));
        assert!(!gpu_supports_exostenza(
            &units("AMD"),
            &units("Radeon RX 7800 XT")
        ));
        assert!(!gpu_supports_exostenza(
            &units("Intel"),
            &units("Arc A770 Graphics")
        ));
        // An accented or non-ASCII name is answered, not declined: neither
        // engine reads it as the three ASCII units of the model token.
        assert!(!gpu_supports_exostenza(
            &units("NVIDIA"),
            &units("\u{017f}TX")
        ));
        assert!(!gpu_supports_exostenza(&units("NVIDIA"), &units("")));
        assert!(gpu_supports_exostenza(
            &units("NVIDIA"),
            &units("NVIDIA GeForce RTX 5090 – Founders Édition")
        ));
    }
}
