use super::*;
use crate::tool_output::literal;

/// `<S S="(?:Error|Output)">(.*?)</S>` with `Singleline | IgnoreCase`, one
/// capture per record, in the order the scan finds them.
pub(super) fn error_output_streams(units: &[u16]) -> Vec<Vec<u16>> {
    let mut found: Vec<Vec<u16>> = Vec::new();
    let mut start = 0usize;
    while start < units.len() {
        let Some(after_prefix) = literal(units, start, STREAM_PREFIX) else {
            start += 1;
            continue;
        };
        let Some(after_name) = STREAM_NAMES
            .iter()
            .find_map(|name| literal(units, after_prefix, name))
        else {
            start += 1;
            continue;
        };
        let Some(after_infix) = literal(units, after_name, STREAM_INFIX) else {
            start += 1;
            continue;
        };
        // `.*?` is the shortest body that still reaches `</S>`, and under
        // `Singleline` every unit - newline included - is a body character.
        let mut closing = None;
        let mut at = after_infix;
        loop {
            if let Some(end) = literal(units, at, STREAM_SUFFIX) {
                closing = Some((at, end));
                break;
            }
            if at >= units.len() {
                break;
            }
            at += 1;
        }
        let Some((body_end, match_end)) = closing else {
            start += 1;
            continue;
        };
        found.push(units[after_infix..body_end].to_vec());
        start = match_end;
    }
    found
}
