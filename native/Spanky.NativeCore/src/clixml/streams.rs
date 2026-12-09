//! The CLIXML envelope: its detection, its record extraction and their join.

use crate::tool_output::{contains_ignore_case, literal};

use super::html::html_decode;
use super::{CARRIAGE_RETURN, LINE_FEED};

/// `String.Replace(oldValue, string.Empty, StringComparison.OrdinalIgnoreCase)`
/// and the `#< CLIXML` detection, both over this nine-unit marker.
pub(super) const CLIXML_MARKER: &str = "#< CLIXML";
/// The second half of the detection: a CLIXML object stream opening tag.
const OBJECTS_MARKER: &str = "<Objs";
/// `<S S="` - the envelope every error and output record is wrapped in.
const STREAM_PREFIX: &str = "<S S=\"";
/// `">` - the end of the attribute that names the stream.
const STREAM_INFIX: &str = "\">";
/// `</S>` - the end of one record.
const STREAM_SUFFIX: &str = "</S>";
/// The two stream names the managed alternation lists, in that order.
const STREAM_NAMES: [&str; 2] = ["Error", "Output"];
/// `Environment.NewLine`, what `string.Join` puts between decoded records.
const LINE_BREAK: [u16; 2] = [CARRIAGE_RETURN, LINE_FEED];

pub(super) fn is_clixml(units: &[u16]) -> bool {
    contains_ignore_case(units, CLIXML_MARKER) || contains_ignore_case(units, OBJECTS_MARKER)
}

/// `string.Join(Environment.NewLine, captures.Select(HtmlDecode))`.
pub(super) fn join_decoded(streams: &[Vec<u16>]) -> Option<Vec<u16>> {
    let mut joined: Vec<u16> = Vec::new();
    for (index, stream) in streams.iter().enumerate() {
        if index != 0 {
            joined.extend_from_slice(&LINE_BREAK);
        }
        joined.extend_from_slice(&html_decode(stream)?);
    }
    Some(joined)
}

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
