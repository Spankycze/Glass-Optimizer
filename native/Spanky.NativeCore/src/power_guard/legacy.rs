//! Ownership proof for the retired `cmd.exe` guard task shape.

use crate::tool_output::{all_ascii, ascii_fold};

use super::text::*;

/// `[ \t]*/D[ \t]+/S[ \t]+/C[ \t]+`: the fixed switch run every released CMD
/// guard task carried. The letters are folded, because `cmd.exe` accepts `/d`
/// and the retired managed rule matched them with `RegexOptions.IgnoreCase` -
/// the opposite of the mode flag above, which is matched exactly because only
/// the application's own spelling can be ours.
fn cmd_switch_run(text: &[u16]) -> Option<usize> {
    let mut at = ascii_space_run(text, 0);
    for letter in [b'D' as u16, b'S' as u16, b'C' as u16] {
        if at + 1 >= text.len() || text[at] != SLASH || ascii_fold(text[at + 1]) != Some(letter) {
            return None;
        }
        // Each switch is followed by at least one space, including the last:
        // without a payload there is nothing that could be ours.
        at = ascii_space_run_required(text, at + 2)?;
    }
    Some(at)
}

/// Trailing whitespace only, which is what `string.TrimEnd()` means after the
/// outer CMD quote has been dropped.
fn trim_end_units(text: &[u16]) -> &[u16] {
    let mut end = text.len();
    while end > 0 && is_whitespace(text[end - 1]) {
        end -= 1;
    }
    &text[..end]
}

/// The same ownership question for the guard shape that earlier releases
/// registered: `cmd.exe /D /S /C ""<our script>" <guid> <ten scalars>"`.
///
/// Without this answer the migration to the host is impossible, because every
/// upgraded machine still carries the retired tasks: `schtasks /Create /F` and
/// `/Delete` are both destructive, so they require proof that the task is ours,
/// and a name alone is shared with anything else on the machine that writes a
/// `cmd.exe` task. The proof is no weaker than the host one - it demands the
/// trusted system `cmd.exe` as the command, our script path as the very first
/// thing the shell runs, and no free-form text after it. What it grants is
/// narrower: the right to replace or delete, never the right to run, because a
/// script any administrator could rewrite must not be launched as LocalSystem by
/// the current application.
///
/// `trusted_cmd` and `script` are identity texts supplied by the caller, so
/// non-ASCII in them means this file cannot fold them and declines; a non-ASCII
/// unit in the scanned XML only ever answers `false`, exactly as the managed
/// `OrdinalIgnoreCase` comparison does for an ASCII needle.
pub(crate) fn legacy_cmd_owned_guid(
    command: &[u16],
    trusted_cmd: &[u16],
    arguments: &[u16],
    script: &[u16],
) -> Option<Option<Vec<u16>>> {
    if script.is_empty() || !all_ascii(script) || !all_ascii(trusted_cmd) {
        return None;
    }
    if !equals_ascii_units(command, trusted_cmd)? {
        return Some(None);
    }
    let Some(switch_end) = cmd_switch_run(arguments) else {
        return Some(None);
    };
    let Some((payload_start, outer_quote)) = quoted_script_at(arguments, switch_end, script) else {
        return Some(None);
    };
    let Some(payload) = script_scalars_payload(arguments, payload_start, outer_quote) else {
        return Some(None);
    };
    Some(guid_and_scalars(payload))
}

/// Skips the optional doubled outer quote and the quoted script; answers where
/// the payload starts and whether the outer quote has to be closed again.
///
/// The quoted script must be the first command, not a path mentioned later: a
/// path in the argument position is not an executed command.
pub(super) fn quoted_script_at(
    arguments: &[u16],
    switch_end: usize,
    script: &[u16],
) -> Option<(usize, bool)> {
    // `schtasks /TR` can keep an outer quote around the whole shell command, so
    // the payload may open with a doubled quote. Both spellings still have to run
    // our script first.
    let mut at = switch_end;
    let outer_quote =
        at + 1 < arguments.len() && arguments[at] == QUOTE && arguments[at + 1] == QUOTE;
    if outer_quote {
        at += 1;
    }
    if at >= arguments.len()
        || arguments[at] != QUOTE
        || !ascii_units_equal_at(arguments, at + 1, script)
        || at + 2 + script.len() > arguments.len()
        || arguments[at + 1 + script.len()] != QUOTE
    {
        return None;
    }
    Some((at + 2 + script.len(), outer_quote))
}

/// The payload after the quoted script: a separator first, then trimming, and
/// the closing quote when the whole command was quoted.
pub(super) fn script_scalars_payload(
    arguments: &[u16],
    payload_start: usize,
    outer_quote: bool,
) -> Option<&[u16]> {
    let payload = &arguments[payload_start..];
    // The managed rule demanded a separator before the first value and at least
    // one unit after it, before any trimming.
    if payload.len() < 2 || !matches!(payload[0], SPACE | TAB) {
        return None;
    }
    let mut payload = trim_units(payload, true);
    if outer_quote {
        if payload.last() != Some(&QUOTE) {
            return None;
        }
        payload = trim_end_units(&payload[..payload.len() - 1]);
    }
    if payload.is_empty() || has_shell_meta(payload) {
        return None;
    }
    Some(payload)
}

/// One GUID and at most ten hex scalars; free-form shell text is not something
/// our own generator ever emitted.
pub(super) fn guid_and_scalars(payload: &[u16]) -> Option<Vec<u16>> {
    let parts = scalar_parts(payload)?;
    let guid = guid_exact(parts[0])?;
    if parts[1..]
        .iter()
        .any(|part| !part.iter().all(|&unit| is_ascii_hex(unit)))
    {
        return None;
    }
    Some(guid.to_vec())
}

/// At most eleven non-empty space/tab separated parts, the first being the GUID.
pub(super) fn scalar_parts(payload: &[u16]) -> Option<Vec<&[u16]>> {
    let mut parts: Vec<&[u16]> = Vec::with_capacity(11);
    for part in payload
        .split(|unit| *unit == SPACE || *unit == TAB)
        .filter(|part| !part.is_empty())
    {
        if parts.len() == 11 {
            return None;
        }
        parts.push(part);
    }
    if parts.is_empty() {
        return None;
    }
    Some(parts)
}
