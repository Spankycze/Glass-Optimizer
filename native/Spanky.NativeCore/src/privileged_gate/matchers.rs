//! Per-executable argument shapes: netsh MTU, pnputil export/remove and powercfg.

use super::digit_run;
use super::equals_ordinal;
use super::is_guid;
use super::is_integer_text;
use super::is_scheme_token;
use super::is_setting_reference;
use super::quoted_run;
use super::split_on_space;
use super::starts_with_ignore_case;
use super::verdict;
use super::BACKSLASH;
use super::DOUBLE_QUOTE;
use super::SPACE;
use crate::tool_output::contains_ignore_case;
use crate::tool_output::equals_ignore_case;
use crate::tool_output::literal;
use crate::upgrade_table::trim;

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
