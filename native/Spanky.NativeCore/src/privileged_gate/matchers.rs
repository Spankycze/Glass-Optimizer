//! One argument rule per executable in the approved list.
//!
//! Each rule is the managed `switch` arm spelled over UTF-16 units, and each
//! returns through `verdict`, so a rejection the two engines could read
//! differently is a decline rather than a refusal.

use crate::tool_output::{
    all_ascii, contains_ignore_case, equals_ignore_case, is_ascii_digit, literal,
};
use crate::upgrade_table::{fold_unit, trim};

use super::{
    ascii_lower, equals_ordinal, verdict, BACKSLASH, CARRIAGE_RETURN, DOUBLE_QUOTE, HYPHEN,
    LINE_FEED, NUL, PLUS, SPACE, UNDERSCORE,
};

/// `args.StartsWith(text, StringComparison.OrdinalIgnoreCase)`.
fn starts_with_ignore_case(units: &[u16], text: &str) -> bool {
    let wanted: Vec<u16> = text.encode_utf16().map(fold_unit).collect();
    units.len() >= wanted.len()
        && units[..wanted.len()]
            .iter()
            .zip(wanted.iter())
            .all(|(&unit, want)| fold_unit(unit) == *want)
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

pub(super) fn netsh_arguments(args: &[u16]) -> Option<bool> {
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

pub(super) fn pnputil_arguments(args: &[u16]) -> Option<bool> {
    if pnputil_export_is_allowed(args) {
        return Some(true);
    }
    verdict(pnputil_remove_is_allowed(args), args)
}

pub(super) fn powercfg_arguments(args: &[u16]) -> Option<bool> {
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
