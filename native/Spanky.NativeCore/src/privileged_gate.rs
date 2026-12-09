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
//! `devtools/probe-privileged-gate-native.ps1` compares these answers with the
//! managed gate over the argument shapes the product actually builds.

mod matchers;
#[cfg(test)]
mod tests;

use crate::privileged_gate::matchers::netsh_arguments;
use crate::privileged_gate::matchers::pnputil_arguments;
use crate::privileged_gate::matchers::powercfg_arguments;
use crate::tool_output::all_ascii;
use crate::tool_output::characters_are_provable;
use crate::tool_output::equals_ignore_case;
use crate::tool_output::is_ascii_digit;
use crate::upgrade_table::fold_unit;
use crate::upgrade_table::trim;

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

/// `args.StartsWith(text, StringComparison.OrdinalIgnoreCase)`.
fn starts_with_ignore_case(units: &[u16], text: &str) -> bool {
    let wanted: Vec<u16> = text.encode_utf16().map(fold_unit).collect();
    units.len() >= wanted.len()
        && units[..wanted.len()]
            .iter()
            .zip(wanted.iter())
            .all(|(&unit, want)| fold_unit(unit) == *want)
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

/// `[0-9a-fA-F]{n}` for one group of a GUID.
fn hex_group(units: &[u16], at: usize, length: usize) -> Option<usize> {
    let end = at.checked_add(length)?;
    let group = units.get(at..end)?;
    group
        .iter()
        .all(|&unit| is_ascii_digit(unit) || matches!(ascii_lower(unit), 0x0061..=0x0066))
        .then_some(end)
}

/// `^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$`,
/// the compiled `RegexOptions.CultureInvariant` rule of the managed gate.
fn is_guid(units: &[u16]) -> bool {
    let mut at = 0usize;
    for (index, length) in [8usize, 4, 4, 4, 12].into_iter().enumerate() {
        let Some(after) = hex_group(units, at, length) else {
            return false;
        };
        at = after;
        if index != 4 {
            if units.get(at) != Some(&HYPHEN) {
                return false;
            }
            at += 1;
        }
    }
    at == units.len()
}

/// `^[A-Za-z0-9_\-]+$` - applied without `IgnoreCase`, so every class is exact.
fn is_setting_token(units: &[u16]) -> bool {
    !units.is_empty()
        && units.iter().all(|&unit| {
            is_ascii_digit(unit)
                || matches!(unit, 0x0041..=0x005A | 0x0061..=0x007A)
                || unit == UNDERSCORE
                || unit == HYPHEN
        })
}

/// `IsPowerSchemeToken`.
fn is_scheme_token(units: &[u16]) -> bool {
    is_guid(units)
        || equals_ignore_case(units, "SCHEME_CURRENT")
        || equals_ignore_case(units, "SCHEME_BALANCED")
}

/// `IsPowerSettingToken`.
fn is_setting_reference(units: &[u16]) -> bool {
    is_guid(units) || is_setting_token(units)
}

/// `int.TryParse(part, out _)`. The managed parse accepts any
/// `char.IsWhiteSpace` around an optional sign, so a token that is not pure
/// ASCII is declined rather than guessed at.
fn is_integer_text(units: &[u16]) -> Option<bool> {
    if !all_ascii(units) {
        return None;
    }
    let trimmed = trim(units);
    let (negative, digits) = match trimmed.first() {
        Some(&PLUS) => (false, &trimmed[1..]),
        Some(&HYPHEN) => (true, &trimmed[1..]),
        _ => (false, trimmed),
    };
    if digits.is_empty() || !digits.iter().all(|&unit| is_ascii_digit(unit)) {
        return Some(false);
    }
    let magnitude = digits.iter().try_fold(0i64, |acc, &unit| {
        acc.checked_mul(10)?.checked_add(i64::from(unit - 0x0030))
    });
    let Some(magnitude) = magnitude else {
        return Some(false);
    };
    let value = if negative { -magnitude } else { magnitude };
    Some(i64::from(i32::MIN) <= value && value <= i64::from(i32::MAX))
}

/// `args.Split(' ', StringSplitOptions.RemoveEmptyEntries)`.
fn split_on_space(units: &[u16]) -> Vec<&[u16]> {
    let mut parts = Vec::new();
    let mut start = 0usize;
    for index in 0..=units.len() {
        if index == units.len() || units[index] == SPACE {
            if index > start {
                parts.push(&units[start..index]);
            }
            start = index + 1;
        }
    }
    parts
}

/// How many units a `[^\"\r\n]+` class holds at `at` - the character class is
/// the same for every engine, so a lone surrogate does not make it uncertain.
fn quoted_run(units: &[u16], at: usize) -> usize {
    let mut index = at;
    while index < units.len() {
        if matches!(
            units[index],
            DOUBLE_QUOTE | CARRIAGE_RETURN | LINE_FEED | NUL
        ) {
            break;
        }
        index += 1;
    }
    index - at
}

fn digit_run(units: &[u16], at: usize) -> usize {
    let mut index = at;
    while index < units.len() && is_ascii_digit(units[index]) {
        index += 1;
    }
    index - at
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
