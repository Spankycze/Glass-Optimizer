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

use crate::tool_output::{characters_are_provable, contains_ignore_case, is_ascii_digit, literal};
use crate::upgrade_table::{fold_unit, trim};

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

fn all_ascii(units: &[u16]) -> bool {
    units.iter().all(|&unit| unit < 0x0080)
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

/// `String.Equals(text, StringComparison.OrdinalIgnoreCase)`, one unit at a time.
fn equals_ignore_case(units: &[u16], text: &str) -> bool {
    let wanted: Vec<u16> = text.encode_utf16().map(fold_unit).collect();
    units.len() == wanted.len()
        && units
            .iter()
            .zip(wanted.iter())
            .all(|(&unit, want)| fold_unit(unit) == *want)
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

/// `^interface ipv[46] set subinterface \"[^\"\r\n]+\" mtu=[0-9]{3,4} store=persistent$`.
/// `[0-9]{3,4}` is followed by a space, so greedy backtracking leaves exactly
/// three or four digits and nothing else.
fn netsh_mtu_is_allowed(args: &[u16]) -> bool {
    let mut at = match literal(args, 0, "interface ipv") {
        Some(at) => at,
        None => return false,
    };
    if !matches!(args.get(at), Some(&0x0034) | Some(&0x0036)) {
        return false;
    }
    at += 1;
    let Some(after) = literal(args, at, " set subinterface ") else {
        return false;
    };
    at = after;
    if args.get(at) != Some(&DOUBLE_QUOTE) {
        return false;
    }
    at += 1;
    let run = quoted_run(args, at);
    if run == 0 {
        return false;
    }
    at += run;
    if args.get(at) != Some(&DOUBLE_QUOTE) {
        return false;
    }
    at += 1;
    let Some(after) = literal(args, at, " mtu=") else {
        return false;
    };
    at = after;
    let digits = digit_run(args, at);
    if !(3..=4).contains(&digits) {
        return false;
    }
    at += digits;
    let Some(end) = literal(args, at, " store=persistent") else {
        return false;
    };
    end == args.len()
}

fn netsh_arguments(args: &[u16]) -> Option<bool> {
    if starts_with_ignore_case(args, "dnsclient set dnsserver ")
        || starts_with_ignore_case(args, "dnsclient add dnsserver ")
    {
        return verdict(
            contains_ignore_case(args, " name=\"") && contains_ignore_case(args, " address="),
            args,
        );
    }
    verdict(netsh_mtu_is_allowed(args), args)
}

/// `^/export-driver \"oem[0-9]+\.inf\" \"[^\"\r\n]+\"$`
fn pnputil_export_is_allowed(args: &[u16]) -> bool {
    let mut at = match literal(args, 0, "/export-driver \"oem") {
        Some(at) => at,
        None => return false,
    };
    let digits = digit_run(args, at);
    if digits == 0 {
        return false;
    }
    at += digits;
    let Some(after) = literal(args, at, ".inf\" \"") else {
        return false;
    };
    at = after;
    let run = quoted_run(args, at);
    if run == 0 {
        return false;
    }
    at += run;
    args.get(at) == Some(&DOUBLE_QUOTE) && at + 1 == args.len()
}

/// `^/remove-device \"(?:USB|HID)\\\\[^\"\r\n]+\"$` - the managed rule needs two
/// literal backslashes after the bus name, which is how the instance identifiers
/// reach `pnputil` from a quoted argument.
fn pnputil_remove_is_allowed(args: &[u16]) -> bool {
    let Some(after_prefix) = literal(args, 0, "/remove-device \"") else {
        return false;
    };
    let after_bus =
        literal(args, after_prefix, "USB").or_else(|| literal(args, after_prefix, "HID"));
    let mut at = match after_bus {
        Some(at) => at,
        None => return false,
    };
    if args.get(at) != Some(&BACKSLASH) || args.get(at + 1) != Some(&BACKSLASH) {
        return false;
    }
    at += 2;
    let run = quoted_run(args, at);
    if run == 0 {
        return false;
    }
    at += run;
    args.get(at) == Some(&DOUBLE_QUOTE) && at + 1 == args.len()
}

fn pnputil_arguments(args: &[u16]) -> Option<bool> {
    if pnputil_export_is_allowed(args) {
        return Some(true);
    }
    verdict(pnputil_remove_is_allowed(args), args)
}

fn powercfg_arguments(args: &[u16]) -> Option<bool> {
    let parts = split_on_space(args);
    if parts.len() == 2 {
        if equals_ignore_case(parts[0], "/setactive") {
            return verdict(is_scheme_token(parts[1]), args);
        }
        if equals_ignore_case(parts[0], "/delete") {
            return verdict(is_guid(parts[1]), args);
        }
        if equals_ignore_case(parts[0], "/duplicatescheme") {
            return verdict(equals_ignore_case(parts[1], "SCHEME_BALANCED"), args);
        }
    }
    if parts.len() == 5 && equals_ignore_case(parts[0], "/setacvalueindex") {
        let value = is_integer_text(parts[4]);
        let tokens_are_valid = is_scheme_token(parts[1])
            && is_setting_reference(parts[2])
            && is_setting_reference(parts[3]);
        return match value {
            None => None,
            Some(false) => verdict(false, args),
            Some(true) => verdict(tokens_are_valid, args),
        };
    }
    if starts_with_ignore_case(args, "/changename ") {
        let Some(first_space) = args.iter().position(|&unit| unit == SPACE) else {
            return verdict(false, args);
        };
        let second_space = args[first_space + 1..]
            .iter()
            .position(|&unit| unit == SPACE)
            .map_or(0, |gap| first_space + 1 + gap);
        if second_space <= first_space {
            return verdict(false, args);
        }
        let guid = &args[first_space + 1..second_space];
        let plan = trim(&args[second_space + 1..]);
        return verdict(
            is_guid(guid) && equals_ordinal(plan, "\"Spankyho Performance\""),
            args,
        );
    }
    verdict(false, args)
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

#[cfg(test)]
mod tests {
    use super::{all_ascii, arguments_allowed, executable_allowed, trim};
    use crate::upgrade_table::is_space;

    fn units(text: &str) -> Vec<u16> {
        text.encode_utf16().collect()
    }

    fn answer(executable: &str, args: &str) -> Option<bool> {
        arguments_allowed(&units(executable), &units(args))
    }

    #[test]
    fn executable_list_needs_no_file_on_disk() {
        assert_eq!(executable_allowed(&units("powercfg.exe")), Some(true));
        assert_eq!(
            executable_allowed(&units("C:\\Windows\\System32\\NETSH.exe")),
            Some(true)
        );
        assert_eq!(executable_allowed(&units("/tmp/notepad.exe")), Some(false));
        assert_eq!(executable_allowed(&units("")), Some(false));
        assert_eq!(executable_allowed(&units("C:\\dir\\")), Some(false));
    }

    #[test]
    fn a_name_that_is_not_ascii_is_not_judged() {
        // A letterlike symbol can fold into an ASCII letter under
        // ToLowerInvariant, so a non-ASCII file name stays with the caller.
        assert_eq!(executable_allowed(&units("\u{00df}c.exe")), None);
        assert!(!all_ascii(&units("\u{00df}c.exe")));
    }

    #[test]
    fn netsh_mtu_and_dnsclient_shapes() {
        assert_eq!(
            answer(
                "netsh.exe",
                "interface ipv4 set subinterface \"Ethernet\" mtu=1492 store=persistent"
            ),
            Some(true)
        );
        assert_eq!(
            answer(
                "netsh.exe",
                "INTERFACE IPV6 SET SUBINTERFACE \"ETH\" MTU=1500 STORE=PERSISTENT"
            ),
            Some(true)
        );
        assert_eq!(
            answer(
                "netsh.exe",
                "interface ipv4 set subinterface \"E\" mtu=15000 store=persistent"
            ),
            Some(false)
        );
        assert_eq!(
            answer(
                "netsh.exe",
                "interface ipv4 set subinterface \"E\" mtu=150 store=persistentx"
            ),
            Some(false)
        );
        assert_eq!(
            answer(
                "netsh.exe",
                "interface ipv5 set subinterface \"E\" mtu=1500 store=persistent"
            ),
            Some(false)
        );
        assert_eq!(
            answer(
                "netsh.exe",
                "interface ipv4 set subinterface \"\" mtu=1500 store=persistent"
            ),
            Some(false)
        );
        assert_eq!(
            answer(
                "netsh.exe",
                "interface ipv4 set subinterface E mtu=1500 store=persistent"
            ),
            Some(false)
        );
        assert_eq!(
            answer(
                "netsh.exe",
                "dnsclient set dnsserver name=\"Ethernet\" address=8.8.8.8"
            ),
            Some(true)
        );
        assert_eq!(
            answer(
                "netsh.exe",
                "DNSCLIENT ADD DNSSERVER NAME=\"x\" ADDRESS=\"y\""
            ),
            Some(true)
        );
        assert_eq!(
            answer("netsh.exe", "dnsclient add dnsserver address=8.8.8.8"),
            Some(false)
        );
        assert_eq!(answer("netsh.exe", "interface ipv4"), Some(false));
    }

    #[test]
    fn powercfg_tokens_follow_the_managed_switch() {
        let guid = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        assert_eq!(
            answer("powercfg.exe", &format!("/setactive {guid}")),
            Some(true)
        );
        assert_eq!(
            answer("powercfg.exe", "/setactive SCHEME_CURRENT"),
            Some(true)
        );
        assert_eq!(
            answer("powercfg.exe", "/setactive scheme_current"),
            Some(true)
        );
        assert_eq!(answer("powercfg.exe", "/setactive nehrac"), Some(false));
        assert_eq!(answer("powercfg.exe", "/setactive"), Some(false));
        assert_eq!(
            answer("powercfg.exe", &format!("/delete {guid}")),
            Some(true)
        );
        assert_eq!(
            answer("powercfg.exe", "/delete SCHEME_CURRENT"),
            Some(false)
        );
        assert_eq!(
            answer("powercfg.exe", "/delete 8c5e7fda-e8bf-4a96-9a85"),
            Some(false)
        );
        assert_eq!(
            answer("powercfg.exe", "/duplicatescheme SCHEME_BALANCED"),
            Some(true)
        );
        assert_eq!(
            answer("powercfg.exe", "/duplicatescheme SCHEME_CURRENT"),
            Some(false)
        );
        assert_eq!(
            answer(
                "powercfg.exe",
                "/setacvalueindex SCHEME_CURRENT SUB_VIDEO VIDEOIDLE 1500"
            ),
            Some(true)
        );
        assert_eq!(
            answer(
                "powercfg.exe",
                "/setacvalueindex SCHEME_CURRENT SUB_VIDEO VIDEOIDLE 2A"
            ),
            Some(false)
        );
        assert_eq!(
            answer(
                "powercfg.exe",
                "/setacvalueindex SCHEME_CURRENT SUB_VIDEO VIDEOIDLE 99999999999"
            ),
            Some(false)
        );
        assert_eq!(
            answer(
                "powercfg.exe",
                "/setacvalueindex SCHEME_CURRENT SUB_VIDEO VID!DLE 1500"
            ),
            Some(false)
        );
        assert_eq!(
            answer(
                "powercfg.exe",
                &format!("/changename {guid} \"Spankyho Performance\"")
            ),
            Some(true)
        );
        assert_eq!(
            answer(
                "powercfg.exe",
                &format!("/changename {guid} \"Other plan\"")
            ),
            Some(false)
        );
        assert_eq!(answer("powercfg.exe", "/changename"), Some(false));
        assert_eq!(answer("powercfg.exe", "/nothingelse"), Some(false));
    }

    #[test]
    fn pnputil_needs_both_backslashes_and_a_quoted_destination() {
        assert_eq!(
            answer(
                "pnputil.exe",
                "/export-driver \"oem12.inf\" \"C:\\Users\\Pepa\\driver\""
            ),
            Some(true)
        );
        assert_eq!(
            answer("pnputil.exe", "/export-driver \"oem.inf\" \"C:\\x\""),
            Some(false)
        );
        assert_eq!(
            answer(
                "pnputil.exe",
                "/remove-device \"USB\\\\VID_046E&PID_7A91\\\\5&1\""
            ),
            Some(true)
        );
        assert_eq!(
            answer("pnputil.exe", "/remove-device \"hid\\\\VID_1\""),
            Some(true)
        );
        assert_eq!(
            answer("pnputil.exe", "/remove-device \"USB\\VID_046E\\\\5&1\""),
            Some(false)
        );
        assert_eq!(
            answer("pnputil.exe", "/remove-device \"PSAL\\\\VID_1\""),
            Some(false)
        );
        assert_eq!(
            answer("pnputil.exe", "/remove-device \"USB\\\\\""),
            Some(false)
        );
    }

    #[test]
    fn the_rest_of_the_contract_is_one_literal_each() {
        assert_eq!(
            answer("dism.exe", "/online /cleanup-image /restorehealth"),
            Some(true)
        );
        assert_eq!(answer("sfc.exe", "/scannow"), Some(true));
        assert_eq!(answer("sfc.exe", "/scannow /offbootdir=c:\\"), Some(false));
        assert_eq!(answer("ipconfig.exe", "/flushdns"), Some(true));
        assert_eq!(answer("usoclient.exe", "StartScan"), Some(true));
        assert_eq!(answer("usoclient.exe", ""), Some(false));
        assert_eq!(answer("cmd.exe", "/c dir"), Some(false));
    }

    #[test]
    fn control_characters_are_declined_not_answered() {
        assert_eq!(answer("sfc.exe", "/scannow\n"), None);
        assert_eq!(answer("ipconfig.exe", "/flushdns\r"), None);
        assert_eq!(answer("usoclient.exe", "StartScan\0"), None);
        // A tab is not a line terminator, so the rejection stands.
        assert_eq!(answer("sfc.exe", "/scan\tnow"), Some(false));
    }

    #[test]
    fn a_fold_the_two_engines_could_read_differently_is_a_decline() {
        // U+0130 has no single-unit lower case, so only .NET can say whether an
        // ignore-case rule accepts it.
        assert_eq!(answer("sfc.exe", "/scan\u{0130}now"), None);
        assert_eq!(answer("sfc.exe", "/scannow\u{0130}"), None);
        // An accepted match never needs the fallback: the fold did hold here.
        assert_eq!(answer("sfc.exe", "/SCANNOW"), Some(true));
    }

    #[test]
    fn a_number_that_is_not_ascii_is_not_judged() {
        assert_eq!(
            answer(
                "powercfg.exe",
                "/setacvalueindex SCHEME_CURRENT SUB_VIDEO VIDEOIDLE \u{00A0}5"
            ),
            None
        );
    }

    #[test]
    fn trimming_and_space_rounds_match_the_managed_table() {
        let text = units("  /setactive\u{00A0} ");
        let kept = trim(&text);
        assert_eq!(kept.len(), 10);
        assert!(is_space(0x0085) && is_space(0x3000));
    }
}
