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
    let wanted: Vec<u16> = needle.encode_utf16().map(fold_unit).collect();
    if units.len() < wanted.len() {
        return false;
    }
    (0..=units.len() - wanted.len()).any(|start| {
        units[start..start + wanted.len()]
            .iter()
            .zip(wanted.iter())
            .all(|(here, want)| fold_unit(*here) == *want)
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
    let wanted: Vec<u16> = text.encode_utf16().map(fold_unit).collect();
    units.len() == wanted.len()
        && units
            .iter()
            .zip(wanted.iter())
            .all(|(&unit, want)| fold_unit(unit) == *want)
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
}
