//! Which line of the guard status log proves a completed run for the expected
//! GUID. A half-written last record must never read as success.

use crate::tool_output::is_ascii_digit;

use super::text::{
    guid_exact, is_empty_guid, is_whitespace, literal_units, BRACKET_CLOSE, BRACKET_OPEN, CR, LF,
    ONE, THREE,
};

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
    if line.iter().all(|&unit| is_whitespace(unit)) {
        return false;
    }
    let Some(expected) = guid_exact(expected_guid) else {
        return false;
    };
    if is_empty_guid(&expected) {
        return false;
    }
    if line.first() != Some(&BRACKET_OPEN) {
        return false;
    }
    let mut content = 1;
    while content < line.len() && !matches!(line[content], BRACKET_CLOSE | CR | LF) {
        content += 1;
    }
    if content - 1 > 100 || content >= line.len() || line[content] != BRACKET_CLOSE {
        return false;
    }
    let at = match literal_units(line, content + 1, b" OK guid=") {
        Some(at) => at,
        None => return false,
    };
    if line.len() < at + 36 {
        return false;
    }
    let Some(reported) = guid_exact(&line[at..at + 36]) else {
        return false;
    };
    let at = match literal_units(line, at + 36, b" repaired=") {
        Some(at) => at,
        None => return false,
    };
    let mut digits = at;
    while digits < line.len() && is_ascii_digit(line[digits]) {
        digits += 1;
    }
    if digits == at || digits - at > 10 {
        return false;
    }
    let at = match literal_units(line, digits, b" attempt=") {
        Some(at) => at,
        None => return false,
    };
    line.len() == at + 1 && matches!(line[at], ONE..=THREE) && reported == expected
}
