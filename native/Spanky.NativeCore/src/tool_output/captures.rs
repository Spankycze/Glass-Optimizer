//! The text a rule pulls out of a tool's output: the digits after a label, the
//! capture group of a match, and the cache-name sanitiser.

use crate::upgrade_table::is_space;
use crate::word_class::is_word_boundary;

use super::provability::{characters_are_provable, fold_and_digit_are_provable};
use super::text::{is_ascii_alphanumeric, is_ascii_digit, literal, space_run};
use super::{DIGIT_0, DIGIT_1, HYPHEN};

/// The rule `spanky_read_tool_text_capture_utf8` is asked for. Each of these
/// replaces one managed `Regex.Match` over text a tool or the app itself wrote.
pub(crate) const CAPTURE_TRIM_NOTIFY: u32 = 1;
pub(crate) const CAPTURE_LAST_ACCESS: u32 = 2;

pub(crate) const EQUALS: u16 = 0x003D;
const UNDERSCORE: u16 = 0x005F;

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
