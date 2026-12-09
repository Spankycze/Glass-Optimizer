//! Digit and label capture helpers for the tool rows.

use super::DIGIT_0;
use super::DIGIT_1;
use super::EQUALS;
use super::HYPHEN;
use crate::tool_output::provability::fold_and_digit_are_provable;
use crate::tool_output::text::is_ascii_digit;
use crate::tool_output::text::literal;
use crate::tool_output::text::space_run;
use crate::upgrade_table::is_space;
use crate::word_class::is_word_boundary;

/// The unit after the digits that start at `at`. `\d` is the Unicode decimal
/// class, and a text carrying one of those outside ASCII is refused before the
/// scan, so here the class is the ten ASCII digits.
pub(crate) fn digit_run(units: &[u16], at: usize) -> usize {
    let mut index = at;
    while index < units.len() && is_ascii_digit(units[index]) {
        index += 1;
    }
    index
}

/// The units a capture group would have been given. The provability guards run
/// before every scan in this file, so no surrogate reaches here and the
/// conversion has nothing to replace.
pub(crate) fn capture(units: &[u16], from: usize, to: usize) -> String {
    String::from_utf16_lossy(&units[from..to])
}

/// `\bNTFS\s+DisableDeleteNotify\s*=\s*([01])\b`: the one digit the TRIM parser
/// reads out of `fsutil behavior query DisableDeleteNotify`.
///
/// `Some(String::new())` is the verdict "this output names no NTFS line", which
/// is what the managed match answers for `ReFS DisableDeleteNotify = 0`; the
/// caller turns the digit itself into the yes-or-no answer.
pub(crate) fn ntfs_trim_notify(units: &[u16]) -> Option<String> {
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
pub(crate) fn label_digits(units: &[u16], label: &str, separator: u16) -> Option<String> {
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
pub(crate) fn set_ac_value_args(units: &[u16]) -> Option<String> {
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
