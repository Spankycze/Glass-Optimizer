//! The privileged launch contract, answered by the core.
//!
//! `PrivilegedProcessRunner` decides whether an elevated process may be started
//! at all. Its rules are a fixed list of executables and one argument shape per
//! executable, so the decision is a pure function of the text the caller already
//! holds. That is the boundary the port law allows: the answer has to be
//! fail-closed, and the managed rules stay in place for every input the core
//! declines to judge.
//!
//! Three answer classes, matching the managed gate unit for unit:
//!
//! * `Some(true)` - the arguments are inside the approved contract;
//! * `Some(false)` - they are outside it, and the caller must refuse;
//! * `None` - no verdict. The core declines whenever .NET and a per-unit fold
//!   could disagree: a carriage return, line feed or NUL anywhere in the text
//!   (the managed `$` anchor also matches before a final line feed, and
//!   `ValidateRequest` rejects all three before the rules ever run), a unit
//!   whose case model the two engines could read differently, an executable
//!   name that is not pure ASCII (`ToLowerInvariant` can turn a letterlike
//!   symbol into an ASCII letter), or a number token that is not pure ASCII
//!   (`int.TryParse` also swallows non-ASCII whitespace such as U+00A0).
//!
//! Split along its seams: the two public gates, the executable list and the
//! comparisons they share stay here, and `matchers` holds the argument rules per
//! executable. Both exports are named exactly as before.
//!
//! `devtools/probe-privileged-gate-native.ps1` compares these answers with the
//! managed gate over the argument shapes the product actually builds.

mod matchers;

#[cfg(test)]
mod tests;

use crate::tool_output::{all_ascii, characters_are_provable, equals_ignore_case};
use crate::upgrade_table::trim;

use matchers::{netsh_arguments, pnputil_arguments, powercfg_arguments};

const DOUBLE_QUOTE: u16 = 0x0022;
const BACKSLASH: u16 = 0x005C;
const SLASH: u16 = 0x002F;
const SPACE: u16 = 0x0020;
const CARRIAGE_RETURN: u16 = 0x000D;
const LINE_FEED: u16 = 0x000A;
const NUL: u16 = 0x0000;
const HYPHEN: u16 = 0x002D;
const UNDERSCORE: u16 = 0x005F;
const PLUS: u16 = 0x002B;

/// `IsAllowedExecutable`: the file name, lowered, out of the approved list.
const EXECUTABLES: [&str; 7] = [
    "netsh.exe",
    "powercfg.exe",
    "pnputil.exe",
    "dism.exe",
    "sfc.exe",
    "ipconfig.exe",
    "usoclient.exe",
];

/// `Path.GetFileName`: everything after the last directory separator. Windows
/// accepts both separators, so the later of the two wins.
fn file_name(units: &[u16]) -> &[u16] {
    let separator = units
        .iter()
        .rposition(|&unit| unit == BACKSLASH || unit == SLASH)
        .map_or(0, |at| at + 1);
    &units[separator..]
}

fn ascii_lower(unit: u16) -> u16 {
    if (0x0041..=0x005A).contains(&unit) {
        unit + 0x20
    } else {
        unit
    }
}

/// `Path.GetFileName(file).ToLowerInvariant()` compared to one ASCII lower-case
/// name. Only the ASCII page is judged here.
fn equals_lowered_name(units: &[u16], name: &str) -> bool {
    units.len() == name.len()
        && units
            .iter()
            .zip(name.bytes())
            .all(|(&unit, want)| ascii_lower(unit) == u16::from(want))
}

/// `String.Equals(text, StringComparison.Ordinal)`.
fn equals_ordinal(units: &[u16], text: &str) -> bool {
    units.iter().copied().eq(text.encode_utf16())
}

/// The `^` and `$` anchors are only settled for text carrying neither a carriage
/// return, a line feed nor a NUL: the managed `$` also matches before a final
/// line feed, and `ValidateRequest` rejects all three characters before any
/// argument rule runs, so text holding one was never judged by the caller.
fn anchors_are_settled(units: &[u16]) -> bool {
    !units
        .iter()
        .any(|&unit| unit == CARRIAGE_RETURN || unit == LINE_FEED || unit == NUL)
}

/// Turns a rule's boolean answer into a verdict: a rejection is reportable only
/// when no unit in the text could fold into one of the literals the rule needs.
fn verdict(answer: bool, args: &[u16]) -> Option<bool> {
    if answer {
        return Some(true);
    }
    characters_are_provable(args).then_some(false)
}

/// One argument contract per executable, the same `switch` arms as the caller.
///
/// `executable` is the name the caller already lowered - `ValidateRequest`
/// computes `Path.GetFileName(file).ToLowerInvariant()` before it asks, and the
/// managed `switch` compares those arms ordinally, so this compares units
/// exactly and never folds again.
///
/// `raw` is the string the caller was handed: `ValidateRequest` rejects the
/// control characters before the rules run and only then trims, so both steps
/// are modelled in that order.
pub fn arguments_allowed(executable: &[u16], raw: &[u16]) -> Option<bool> {
    if !anchors_are_settled(raw) {
        return None;
    }
    let args = trim(raw);
    if equals_ordinal(executable, "netsh.exe") {
        return netsh_arguments(args);
    }
    if equals_ordinal(executable, "powercfg.exe") {
        return powercfg_arguments(args);
    }
    if equals_ordinal(executable, "pnputil.exe") {
        return pnputil_arguments(args);
    }
    if equals_ordinal(executable, "dism.exe") {
        return verdict(
            equals_ignore_case(args, "/Online /Cleanup-Image /RestoreHealth"),
            args,
        );
    }
    if equals_ordinal(executable, "sfc.exe") {
        return verdict(equals_ignore_case(args, "/scannow"), args);
    }
    if equals_ordinal(executable, "ipconfig.exe") {
        return verdict(equals_ignore_case(args, "/flushdns"), args);
    }
    if equals_ordinal(executable, "usoclient.exe") {
        return verdict(equals_ignore_case(args, "StartScan"), args);
    }
    Some(false)
}

/// `IsAllowedExecutable`: the file name of a path, lowered, against the list.
pub fn executable_allowed(file: &[u16]) -> Option<bool> {
    let name = file_name(file);
    if EXECUTABLES
        .iter()
        .any(|allowed| equals_lowered_name(name, allowed))
    {
        return Some(true);
    }
    all_ascii(name).then_some(false)
}
