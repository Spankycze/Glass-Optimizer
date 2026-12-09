//! The guard status log line that proves a completed run.

use crate::tool_output::is_ascii_digit;

use super::text::*;

/// The status line the guard appends after a run: `[stamp] OK guid=…
/// repaired=… attempt=…`, anchored at both ends and case sensitive, which is
/// how the managed regex was compiled. Nothing here declines: the pattern is
/// ASCII literals and ranges, so text outside ASCII only ever answers `false`,
/// which is the same answer the managed engine gives for it.
pub(crate) fn status_line_is_successful(
    line: &[u16],
    expected_guid: &[u16],
    complete: bool,
) -> bool {
    if !complete {
        return false;
    }
    let Some(expected) = expected_status_guid(line, expected_guid) else {
        return false;
    };
    let Some(after_bracket) = bracket_end(line) else {
        return false;
    };
    let Some(guid_end) = reported_guid_end(line, after_bracket) else {
        return false;
    };
    let Some(reported) = guid_exact(&line[guid_end - 36..guid_end]) else {
        return false;
    };
    let Some(repaired_end) = repaired_count_end(line, guid_end) else {
        return false;
    };
    attempt_suffix_matches(line, repaired_end) && reported == expected
}

/// The expected GUID, or `None` for a blank line or an unusable/empty GUID.
pub(super) fn expected_status_guid(line: &[u16], expected_guid: &[u16]) -> Option<[u16; 36]> {
    if line.iter().all(|&unit| is_whitespace(unit)) {
        return None;
    }
    let expected = guid_exact(expected_guid)?;
    if is_empty_guid(&expected) {
        return None;
    }
    Some(expected)
}

/// Index just past the `]` of the `[stamp]` bracket; the stamp is at most 100 units.
pub(super) fn bracket_end(line: &[u16]) -> Option<usize> {
    if line.first() != Some(&BRACKET_OPEN) {
        return None;
    }
    let mut content = 1;
    while content < line.len() && !matches!(line[content], BRACKET_CLOSE | CR | LF) {
        content += 1;
    }
    if content - 1 > 100 || content >= line.len() || line[content] != BRACKET_CLOSE {
        return None;
    }
    Some(content + 1)
}

/// The GUID after ` OK guid=`; answers the index where it ends.
pub(super) fn reported_guid_end(line: &[u16], at: usize) -> Option<usize> {
    let at = literal_units(line, at, b" OK guid=")?;
    if line.len() < at + 36 {
        return None;
    }
    Some(at + 36)
}

/// The repaired count after ` repaired=`; answers the index where its digits end.
pub(super) fn repaired_count_end(line: &[u16], at: usize) -> Option<usize> {
    let at = literal_units(line, at, b" repaired=")?;
    let mut digits = at;
    while digits < line.len() && is_ascii_digit(line[digits]) {
        digits += 1;
    }
    if digits == at || digits - at > 10 {
        return None;
    }
    Some(digits)
}

/// ` attempt=` followed by one digit 1..=3, and nothing after it.
pub(super) fn attempt_suffix_matches(line: &[u16], at: usize) -> bool {
    let Some(at) = literal_units(line, at, b" attempt=") else {
        return false;
    };
    line.len() == at + 1 && matches!(line[at], ONE..=THREE)
}
