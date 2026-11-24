//! The name and path shapes a mutation is allowed to be given, answered by the
//! core.
//!
//! Three validators stand in front of machine writes: a Windows service name is
//! the key of a receipt file and of the `sc`-equivalent start-type write, so a
//! name with anything else in it could escape the receipt directory or be read
//! back as another service; a scheduled task path decides which task folder the
//! scheduler creates, and a `..` segment or a doubled separator would point
//! outside the application's own tree; a device instance id says which bus
//! `pnputil /remove-device` is allowed to be handed, and an id that is not on
//! one of the two enumerations would remove something the inventory never
//! listed. All three are pure functions of one text the caller already holds, so
//! they are the boundary the port law allows: the answer has to be fail-closed.
//!
//! Neither of the first two rules needs the ASCII gate that davka 100's list
//! membership needs, because the managed prelude is subsumed by the rule itself.
//! `IsNullOrWhiteSpace` calls a name blank only when every character is
//! whitespace, and no whitespace character is an ASCII letter, digit, `_` or
//! `-`, so the character test rejects a blank name on its own - except for the
//! empty text, where `All` is vacuously true and the core rejects it
//! explicitly. For the task path the leading separator test does the same
//! work: no whitespace is `\`, so a blank or empty path fails there. Nothing
//! in either rule reads a case table or a Unicode category, so the answer is
//! exact for every input the managed rule can be handed. The third rule does
//! compare case, and only against the six ASCII letters of its two bus names,
//! which is the one comparison the measured runtime and `ascii_fold` agree on
//! for every unit - see the rule itself.

use crate::tool_output::{ascii_word, equals_ascii, is_ascii_digit, is_ascii_letter};

const BACKSLASH: u16 = 0x005C;
/// The two instance-id prefixes `RemoveAsync` accepts before it names a device
/// to `pnputil /remove-device`.
const USB_ENUMERATION: &str = "USB";
const HID_ENUMERATION: &str = "HID";
const FULL_STOP: u16 = 0x002E;
const UNDERSCORE: u16 = 0x005F;
const HYPHEN: u16 = 0x002D;
const NUL: u16 = 0x0000;
const LINE_FEED: u16 = 0x000A;
const CARRIAGE_RETURN: u16 = 0x000D;

/// `ValidateServiceStartName`: at most eighty units of `[A-Za-z0-9_-]`, which
/// is also what `service.Length > 80` measures - a managed string is UTF-16
/// units, so a surrogate pair costs two and the managed bound is the same bound.
pub fn service_start_name_is_valid(units: &[u16]) -> bool {
    !units.is_empty()
        && units.len() <= 80
        && units.iter().all(|&unit| {
            is_ascii_letter(unit) || is_ascii_digit(unit) || unit == UNDERSCORE || unit == HYPHEN
        })
}

/// `TaskSchedulerService.ValidatePath`: an absolute task folder that is neither
/// empty nor the root itself, holds no doubled separator, no control unit, and
/// no `.` or `..` segment.
pub fn task_path_is_valid(units: &[u16]) -> bool {
    units.first() == Some(&BACKSLASH)
        && units.last() != Some(&BACKSLASH)
        && !units.windows(2).any(|pair| pair == [BACKSLASH, BACKSLASH])
        && !units
            .iter()
            .any(|&unit| unit == NUL || unit == LINE_FEED || unit == CARRIAGE_RETURN)
        && units
            .split(|&unit| unit == BACKSLASH)
            .filter(|segment| !segment.is_empty())
            .all(|segment| segment != [FULL_STOP] && segment != [FULL_STOP, FULL_STOP])
}

/// `Regex.IsMatch(instanceId, "^(USB|HID)\\\\", IgnoreCase)`: the two bus
/// enumerations whose device `pnputil /remove-device` is allowed to be handed.
///
/// The pattern reads four units and nothing after them, and only the six letters
/// of the two alternatives have a case, so the whole rule is one ignore-case
/// window plus one separator test. A unit outside ASCII in a letter position is
/// `false` here and for the managed pattern too: `IgnoreCase` compares the upper
/// case of the unit it holds, and the probe swept every BMP unit into every one
/// of those six positions on both the legacy and the ICU engine and found no
/// text the pattern accepted and this rule refused.
pub fn instance_id_is_bus_enumeration(instance_id: &[u16]) -> bool {
    let Some(head) = instance_id.get(..3) else {
        return false;
    };
    instance_id.get(3) == Some(&BACKSLASH)
        && (equals_ascii(head, &ascii_word(USB_ENUMERATION))
            || equals_ascii(head, &ascii_word(HID_ENUMERATION)))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn units(text: &str) -> Vec<u16> {
        text.encode_utf16().collect()
    }

    fn name_is_valid(text: &str) -> bool {
        service_start_name_is_valid(&units(text))
    }

    fn path_is_valid(text: &str) -> bool {
        task_path_is_valid(&units(text))
    }

    fn bus_enumeration(text: &str) -> bool {
        instance_id_is_bus_enumeration(&units(text))
    }

    #[test]
    fn a_service_name_of_the_allowed_alphabet_is_valid() {
        for name in [
            "Spooler",
            "wuauserv",
            "WSearch",
            "Spanky_Agent-2",
            "0",
            "a",
            &"x".repeat(80),
        ] {
            assert!(name_is_valid(name), "rejected {name}");
        }
    }

    #[test]
    fn anything_outside_the_alphabet_or_the_bound_is_rejected() {
        for name in [
            "",
            " ",
            "\t",
            &" ".repeat(4),
            "svc;net stop x",
            "svc..x",
            "svc/x",
            "svc\\x",
            "svc name",
            "svc.exé",
            "svc\u{0000}",
            &"x".repeat(81),
        ] {
            assert!(!name_is_valid(name), "accepted {name:?}");
        }
    }

    #[test]
    fn a_task_folder_under_the_scheduler_root_is_valid() {
        for path in [
            "\\SpankyOptimizer",
            "\\SpankyOptimizer\\Maintenance",
            "\\Microsoft\\Windows\\AppResolver",
            "\\a",
            "\\Spooler-2_0",
        ] {
            assert!(path_is_valid(path), "rejected {path}");
        }
    }

    #[test]
    fn a_path_that_escaped_or_is_only_a_separator_is_rejected() {
        for path in [
            "",
            " ",
            "\\",
            "\\\\SpankyOptimizer",
            "\\SpankyOptimizer\\",
            "\\SpankyOptimizer\\\\Maintenance",
            "\\..\\Windows",
            "\\SpankyOptimizer\\..",
            "\\a\\.\\b",
            "\\a\\..\\b",
            "\\SpankyOptimizer\\Maintenance\\",
            "\\Spanky\u{0000}Optimizer",
            "\\Spanky\nOptimizer",
            "\\Spanky\rOptimizer",
            "SpankyOptimizer",
        ] {
            assert!(!path_is_valid(path), "accepted {path:?}");
        }
    }

    #[test]
    fn a_non_ascii_name_decides_without_a_case_table() {
        // Neither rule reads a case mapping or a Unicode category, so unlike
        // the list membership of davka 100 these answers hold above U+007F. A
        // dotless i is not an ASCII letter for `All`, so the service name is
        // rejected; the same unit sitting in a task folder name is accepted,
        // because no test of that rule looks at what the letter is.
        assert!(!name_is_valid("svc\u{131}"));
        assert!(!name_is_valid("svc\u{212A}"));
        assert!(path_is_valid("\\Spanky\u{131}Optimizer"));
        assert!(path_is_valid("\\Spanky\u{00A0}Optimizer"));
        assert!(!path_is_valid("\u{00A0}"));
        assert!(!path_is_valid("\u{212A}"));
    }

    #[test]
    fn a_device_of_either_bus_enumeration_is_named() {
        for id in [
            r"USB\VID_046D&PID_C08B",
            r"usb\vid_046d&pid_c08b",
            r"USB\Vid_046d&Pid_c08b",
            r"HID\VID_045E&PID_07A4",
            r"hId\vId_0000",
            r"USB\",
        ] {
            assert!(bus_enumeration(id), "rejected {id}");
        }
    }

    #[test]
    fn a_device_of_anything_else_is_not() {
        // The separator is part of the pattern, so the three letters alone name
        // nothing, and an id that only mentions a bus later on is not on it.
        for id in [
            "",
            " ",
            "USB",
            "USBX",
            "XUSB\\VID_0",
            "USB VID_0",
            "USB/VID_0",
            "\\USB\\VID_0",
            "PCI\\VEN_8086",
            "BTHENUM\\",
            "USB\r\\VID_0",
        ] {
            assert!(!bus_enumeration(id), "accepted {id:?}");
        }
    }

    #[test]
    fn a_unit_outside_ascii_is_not_one_of_the_six_letters() {
        // The measured half of the rule above: a long s sitting where the `S` of
        // `USB` is, and a dotless i where the `I` of `HID` is, are rejected by
        // the managed pattern as well.
        assert!(!bus_enumeration("US\u{017F}\\Device"));
        assert!(!bus_enumeration("H\u{0131}D\\Device"));
        assert!(!bus_enumeration("\u{212a}SB\\Device"));
        // Past the separator the id is never read, so it may be anything.
        assert!(bus_enumeration("USB\\Klávesnice Člověk"));
    }
}
