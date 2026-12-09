//! Ownership proof for the installed host task shape.

use crate::tool_output::{all_ascii, is_ascii_digit};

use super::text::*;

/// `Some(Some(guid))` when the action is ours, `Some(None)` when it is not, and
/// `None` when this file cannot read one of the texts it was handed.
///
/// `command` and `arguments` arrive exactly as the managed caller prepared them:
/// the `<Command>` value already trimmed of surrounding whitespace and of the
/// quotes around it. `trusted_host` is the RuntimeHost path the caller intends to
/// register, and `flag` the mode switch that makes a run the power plan guard
/// rather than the fan agent.
pub(crate) fn owned_exec_guid(
    command: &[u16],
    trusted_host: &[u16],
    arguments: &[u16],
    flag: &[u16],
) -> Option<Option<Vec<u16>>> {
    if flag.is_empty() || !all_ascii(flag) {
        // A mode flag outside ASCII is not this rule's to interpret; the managed
        // caller keeps that case.
        return None;
    }
    if !equals_ascii_units(command, trusted_host)? {
        return Some(None);
    }
    let Some(payload_at) = guard_flag_run(arguments, flag) else {
        return Some(None);
    };
    let remainder = trim_units(&arguments[payload_at..], true);
    if remainder.is_empty() || has_shell_meta(remainder) {
        return Some(None);
    }
    let mut parts = [&[][..]; 6];
    let mut part_count = 0usize;
    for part in remainder
        .split(|unit| *unit == SPACE || *unit == TAB)
        .filter(|part| !part.is_empty())
    {
        if part_count == parts.len() {
            return Some(None);
        }
        parts[part_count] = part;
        part_count += 1;
    }
    if part_count != parts.len() {
        // The guard's contract is one GUID and exactly five profile scalars: a
        // shorter run cannot state them, a longer one is somebody else's command
        // that only starts like ours.
        return Some(None);
    }
    let Some(guid) = guid_exact(parts[0]) else {
        return Some(None);
    };
    // Every remaining parameter is a decimal profile value. Free-form text, and
    // the hexadecimal duplicates the CMD guard needed, are not ours.
    if parts[1..]
        .iter()
        .any(|part| part.is_empty() || !part.iter().all(|&unit| is_ascii_digit(unit)))
    {
        return Some(None);
    }
    Some(Some(guid.to_vec()))
}
