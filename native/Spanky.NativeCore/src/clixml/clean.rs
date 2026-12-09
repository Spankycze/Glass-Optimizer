use super::html::{html_decode, is_ascii_hex};
use super::streams::error_output_streams;
use super::*;
use crate::tool_output::{
    characters_are_provable, contains_ignore_case, is_ascii_digit, is_ascii_letter, literal,
};
use crate::upgrade_table::trim;

/// `CleanPowerShellMessage`, the text the PowerShell center shows after a run.
pub fn clean_powershell_message(units: &[u16]) -> Option<String> {
    if units.contains(&0) || !characters_are_provable(units) {
        return None;
    }
    let trimmed = trim(units);
    let decoded = if is_clixml(trimmed) {
        let streams = error_output_streams(trimmed);
        if streams.is_empty() {
            trimmed.to_vec()
        } else {
            join_decoded(&streams)?
        }
    } else {
        trimmed.to_vec()
    };
    // No second fold guard is needed: the decoder emits a surrogate unit only as
    // one half of the pair it just built, and every case-insensitive step below
    // looks for a needle of ASCII units, which no case model - per unit or per
    // scalar - maps onto a surrogate half.
    let without_transport = remove_transport_escapes(&decoded);
    let without_marker = remove_clixml_marker(&without_transport);
    let without_control = remove_control_sequences(&without_marker);
    Some(String::from_utf16_lossy(trim(&without_control)))
}

fn is_clixml(units: &[u16]) -> bool {
    contains_ignore_case(units, CLIXML_MARKER) || contains_ignore_case(units, OBJECTS_MARKER)
}

/// `string.Join(Environment.NewLine, captures.Select(HtmlDecode))`.
fn join_decoded(streams: &[Vec<u16>]) -> Option<Vec<u16>> {
    let mut joined: Vec<u16> = Vec::new();
    for (index, stream) in streams.iter().enumerate() {
        if index != 0 {
            joined.extend_from_slice(&LINE_BREAK);
        }
        joined.extend_from_slice(&html_decode(stream)?);
    }
    Some(joined)
}

/// `Regex.Replace(value, "_x[0-9A-Fa-f]{4}_", string.Empty)` - the transport
/// escape PowerShell puts around control characters it cannot emit.
fn remove_transport_escapes(units: &[u16]) -> Vec<u16> {
    let mut out: Vec<u16> = Vec::with_capacity(units.len());
    let mut index = 0usize;
    while index < units.len() {
        if units[index] == UNDERSCORE
            && units.get(index + 1) == Some(&LOWER_X)
            && units.len() - index >= 7
            && units[index + 2..index + 6]
                .iter()
                .all(|&unit| is_ascii_hex(unit))
            && units[index + 6] == UNDERSCORE
        {
            index += 7;
            continue;
        }
        out.push(units[index]);
        index += 1;
    }
    out
}

/// `value.Replace("#< CLIXML", string.Empty, StringComparison.OrdinalIgnoreCase)`,
/// which drops the declaration while the records it headed are already decoded.
fn remove_clixml_marker(units: &[u16]) -> Vec<u16> {
    let mut out: Vec<u16> = Vec::with_capacity(units.len());
    let mut index = 0usize;
    while index < units.len() {
        if let Some(end) = literal(units, index, CLIXML_MARKER) {
            index = end;
            continue;
        }
        out.push(units[index]);
        index += 1;
    }
    out
}

/// `Regex.Replace(value, "\u001B\\[[0-9;]*[A-Za-z]", string.Empty)` - the ANSI
/// control sequences a terminal-formatted host leaves behind.
fn remove_control_sequences(units: &[u16]) -> Vec<u16> {
    let mut out: Vec<u16> = Vec::with_capacity(units.len());
    let mut index = 0usize;
    while index < units.len() {
        if units[index] == ESCAPE && units.get(index + 1) == Some(&OPEN_BRACKET) {
            let parameters = index + 2;
            let mut run = parameters;
            while run < units.len() && (is_ascii_digit(units[run]) || units[run] == SEMICOLON) {
                run += 1;
            }
            // The greedy `[0-9;]*` gives units back until the letter fits, so
            // the longest parameter run that still ends on a letter wins.
            let mut at = run;
            let mut ended = None;
            loop {
                if units.get(at).is_some_and(|&unit| is_ascii_letter(unit)) {
                    ended = Some(at + 1);
                    break;
                }
                if at == parameters {
                    break;
                }
                at -= 1;
            }
            if let Some(end) = ended {
                index = end;
                continue;
            }
        }
        out.push(units[index]);
        index += 1;
    }
    out
}
