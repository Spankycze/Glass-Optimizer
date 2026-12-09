//! The proof for the task the current host registers: whether a Task Scheduler
//! action found in the scanned XML is ours, and which GUID it carries.

use crate::tool_output::{all_ascii, is_ascii_digit};

use super::text::{
    ascii_space_run, ascii_space_run_required, ascii_units_exact_at, equals_ascii_units,
    guid_exact, has_shell_meta, trim_units, SPACE, TAB,
};

/// `[ \t]*--power-plan-guard[ \t]+` - where the guard's own parameters begin,
/// which is where the managed rule slices the arguments.
///
/// The letters must match exactly, unlike the old `/D /S /C` run, which folded
/// case because `cmd.exe` accepts `/d`. The proof answers "may this action be
/// replaced because it is ours", and only the spelling the application emits is
/// ours: the managed rule is a case-sensitive `RegexOptions.CultureInvariant`
/// pattern, so folding here would let the core claim a task the managed reader
/// denies. The host binary itself still accepts a case variant (an argument is
/// not an identity), which is why a variant loses replacement rights rather than
/// protection semantics.
fn guard_flag_run(text: &[u16], flag: &[u16]) -> Option<usize> {
    if flag.is_empty() || !all_ascii(flag) {
        return None;
    }
    let at = ascii_space_run(text, 0);
    if !ascii_units_exact_at(text, at, flag) {
        return None;
    }
    ascii_space_run_required(text, at + flag.len())
}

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
