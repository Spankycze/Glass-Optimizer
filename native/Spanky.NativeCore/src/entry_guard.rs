//! What an archive listing is allowed to contain, answered by the core.
//!
//! `ArchiveSafetyService` runs before `tar` extracts a driver snapshot, and its
//! two rules are the only thing standing between a downloaded archive and the
//! file system: every listed member must be an ordinary path under the
//! destination, and every entry type must be a plain file or directory. A link
//! or device member, or a member named `..`, `NUL.txt` or `COM1.sys`, either
//! writes outside the destination or blocks the extraction on a console device.
//! The rule is a pure function of text the caller already holds, so it is the
//! boundary the port law allows: the answer has to be fail-closed.
//!
//! Both rules are answered for the whole text, without the ASCII gate that
//! davka 100's list membership needs. Every test here is either an exact unit
//! comparison (`"."`, `".."`, a trailing space, `unit < 0x20`, the reserved
//! characters, the first character of a listing line) or an ignore-case
//! comparison against a pure-ASCII needle. For the latter the measured runtime
//! behaviour is what makes the answer safe: `StringComparer.OrdinalIgnoreCase`
//! does not fold any unit at or above U+0080 into an ASCII letter, so
//! `CoN\u{131}N$` is not `CONIN$` there while a Unicode table lookup on either
//! side could make it one. The core therefore keeps the three superscript
//! digits U+00B9, U+00B2 and U+00B3 - which Win32 reserves beside `1` to `9`
//! and which the managed rule names literally - and declines every other unit
//! outside ASCII, where the managed rule decides exactly as it did before.
//!
//! The two questions that are not text rules stay managed: `IsNullOrWhiteSpace`
//! and `Path.IsPathRooted`. Rootedness is Win32 path grammar - the measured
//! runtime calls `C:relative\x` and even a bare `C:` rooted, but not `a:bat` -
//! and transliterating that parser would port the source runtime rather than
//! this application's rule. So do the two exception messages, which name the
//! segment they reject: a rejection therefore walks the segments once more in
//! managed code to build the message, while an accepted member is let through on
//! this answer alone.

use crate::upgrade_table::fold_unit;

const BACKSLASH: u16 = 0x005C;
const FULL_STOP: u16 = 0x002E;
const SPACE: u16 = 0x0020;
const LINE_FEED: u16 = 0x000A;
const CARRIAGE_RETURN: u16 = 0x000D;
const HYPHEN: u16 = 0x002D;
const LOWER_D: u16 = 0x0064;

/// Device names that win the whole name, whatever follows in the extension
/// position: `NUL`, `NUL.txt` and `NUL.dat` are all the same device.
const RESERVED_DEVICES: [&str; 6] = ["CON", "CONIN$", "CONOUT$", "PRN", "AUX", "NUL"];

/// Port aliases, which Win32 reserves with a digit in the fourth unit.
const PORT_PREFIXES: [&str; 2] = ["COM", "LPT"];

/// The digit a port alias may end with: `1` to `9` and the three superscripts
/// the managed rule lists beside them.
fn is_port_digit(unit: u16) -> bool {
    (0x0031..=0x0039).contains(&unit) || matches!(unit, 0x00B9 | 0x00B2 | 0x00B3)
}

/// A unit the ignore-case comparisons of this module can still be trusted on:
/// ASCII, or one of the three superscript digits the rule itself names.
fn is_decidable(unit: u16) -> bool {
    unit < 0x0080 || matches!(unit, 0x00B9 | 0x00B2 | 0x00B3)
}

/// `String.Equals(text, OrdinalIgnoreCase)` for an ASCII needle.
fn equals_ignore_case(units: &[u16], needle: &str) -> bool {
    units.len() == needle.len()
        && units
            .iter()
            .zip(needle.bytes())
            .all(|(&unit, wanted)| fold_unit(unit) == fold_unit(u16::from(wanted)))
}

/// `String.StartsWith(text, OrdinalIgnoreCase)` for an ASCII needle.
fn starts_with_ignore_case(units: &[u16], needle: &str) -> bool {
    units.len() >= needle.len()
        && units[..needle.len()]
            .iter()
            .zip(needle.bytes())
            .all(|(&unit, wanted)| fold_unit(unit) == fold_unit(u16::from(wanted)))
}

/// `part.Split('.')[0]`: the name up to the first dot, which is what Win32
/// compares against a device alias.
fn device_of(part: &[u16]) -> &[u16] {
    part.iter()
        .position(|&unit| unit == FULL_STOP)
        .map_or(part, |dot| &part[..dot])
}

/// One character of the set `c is ':' or '<' or '>' or '"' or '|' or '?' or '*'`.
fn is_reserved_character(unit: u16) -> bool {
    matches!(
        unit,
        0x003A | 0x003C | 0x003E | 0x0022 | 0x007C | 0x003F | 0x002A
    )
}

/// `ValidateListedEntry` for everything after the whitespace and rootedness
/// prelude, over the entry the caller already normalised to backslashes.
///
/// `Some(true)` means every segment is a name Windows will extract under the
/// destination, `Some(false)` is the rejection the managed rule throws for, and
/// `None` is text the core does not judge.
pub fn archive_entry_parts_are_safe(units: &[u16]) -> Option<bool> {
    if !units.iter().all(|&unit| is_decidable(unit)) {
        return None;
    }
    let mut segments = units
        .split(|&unit| unit == BACKSLASH)
        .filter(|segment| !segment.is_empty())
        .peekable();
    // tar prefixes root-relative members with "./", which the managed loop
    // skips only in the first position.
    if segments.peek().is_some_and(|first| *first == [FULL_STOP]) {
        segments.next();
    }
    for part in segments {
        if part == [0x002E, 0x002E]
            || part == [FULL_STOP]
            || part.last() == Some(&SPACE)
            || part.last() == Some(&FULL_STOP)
            || part
                .iter()
                .any(|&unit| unit < 0x0020 || is_reserved_character(unit))
        {
            return Some(false);
        }
        let device = device_of(part);
        if RESERVED_DEVICES
            .iter()
            .any(|name| equals_ignore_case(device, name))
            || (device.len() == 4
                && PORT_PREFIXES
                    .iter()
                    .any(|name| starts_with_ignore_case(device, name))
                && is_port_digit(device[3]))
        {
            return Some(false);
        }
    }
    Some(true)
}

/// The lines of a listing, split the way
/// `String.Split(new[]{'\r','\n'}, StringSplitOptions.RemoveEmptyEntries)`
/// splits them: every carriage return and line feed is a separator on its own,
/// and a run of them yields no line.
fn listing_lines(units: &[u16]) -> impl Iterator<Item = &[u16]> {
    units
        .split_inclusive(|&unit| unit == LINE_FEED || unit == CARRIAGE_RETURN)
        .map(|chunk| {
            let end = chunk
                .iter()
                .rposition(|&unit| unit != LINE_FEED && unit != CARRIAGE_RETURN)
                .map_or(0, |last| last + 1);
            &chunk[..end]
        })
        .filter(|line| !line.is_empty())
}

/// `ValidateVerboseEntryTypes` for its per-line test: `bsdtar` begins each
/// `-tvf` line with the POSIX entry type and only an ordinary file (`-`) or a
/// directory (`d`) may be extracted. An empty listing is vacuously plain - the
/// managed rule throws for it, and for one over twenty thousand lines, before
/// it ever asks.
pub fn archive_listing_types_are_plain(units: &[u16]) -> bool {
    listing_lines(units).all(|line| matches!(line[0], HYPHEN | LOWER_D))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn units(text: &str) -> Vec<u16> {
        text.encode_utf16().collect()
    }

    /// The managed prelude normalises `/` to `\` before the loop; the tests do
    /// the same so they exercise the same text the export receives.
    fn safe(entry: &str) -> Option<bool> {
        let normalized: Vec<u16> = entry
            .encode_utf16()
            .map(|unit| if unit == 0x002F { BACKSLASH } else { unit })
            .collect();
        archive_entry_parts_are_safe(&normalized)
    }

    fn listing(entry: &str) -> bool {
        archive_listing_types_are_plain(&units(entry))
    }

    #[test]
    fn an_ordinary_member_path_is_safe() {
        for entry in [
            "drivers\\setup.exe",
            "drivers\\sub\\config.ini",
            ".",
            ".\\drivers\\setup.exe",
            "./drivers/setup.exe",
            "a",
        ] {
            assert_eq!(safe(entry), Some(true), "rejected {entry:?}");
        }
    }

    #[test]
    fn an_escape_or_a_bad_character_is_rejected() {
        for entry in [
            "..",
            "drivers\\..\\escape.exe",
            "drivers/..",
            "drivers\\trailing. ",
            "drivers\\trailing.",
            "drivers\\payload:stream",
            "drivers\\pipe|name",
            "drivers\\a<b>c\"d?.txt",
            "drivers\\tab\tname",
            "drivers\\\u{1}control",
        ] {
            assert_eq!(safe(entry), Some(false), "accepted {entry:?}");
        }
    }

    #[test]
    fn a_reserved_device_name_is_rejected_whatever_its_case_or_extension() {
        for entry in [
            "CON",
            "con",
            "CoN.txt",
            "drivers\\NUL.txt",
            "drivers\\nul",
            "system\\CONOUT$.txt",
            "CONIN$",
            "PRN.dat",
            "aux",
        ] {
            assert_eq!(safe(entry), Some(false), "accepted {entry:?}");
        }
    }

    #[test]
    fn a_port_alias_with_a_digit_is_rejected() {
        for entry in [
            "drivers\\COM1.sys",
            "drivers\\com9.dll",
            "drivers\\LPT3.txt",
            "drivers\\lpt1",
            "drivers\\COM\u{00B9}.sys",
            "drivers\\LPT\u{00B2}.dll",
            "drivers\\COM\u{00B3}",
            "drivers\\LPT\u{00B3}.txt",
        ] {
            assert_eq!(safe(entry), Some(false), "accepted {entry:?}");
        }
        // A port name without a digit, or with a tenth unit, is an ordinary file.
        assert_eq!(safe("drivers\\COM.sys"), Some(true));
        assert_eq!(safe("drivers\\COM10.sys"), Some(true));
        assert_eq!(safe("drivers\\COMA.sys"), Some(true));
    }

    #[test]
    fn a_name_outside_ascii_and_the_superscripts_is_no_verdict() {
        // The managed comparer does not fold these to ASCII, so the core could
        // only guess; it declines and the managed rule decides.
        assert_eq!(safe("drivers\\CoN\u{131}N$"), None);
        assert_eq!(safe("drivers\\ünïcode.exe"), None);
        assert_eq!(safe("drivers\\K\u{212A}.exe"), None);
        assert_eq!(safe("drivers\\setup.exe"), Some(true));
    }

    #[test]
    fn only_a_plain_file_or_directory_may_be_extracted() {
        assert!(listing(
            "-rw-r--r-- 0 0 12 Jan 1 00:00 drivers/setup.exe\n\
             drwxr-xr-x 0 0 0 Jan 1 00:00 drivers/\n"
        ));
        assert!(listing(
            "-rw-r--r-- 0 0 12 Jan 1 00:00 a\r\n-rw-r--r-- 0 0 1 Jan 1 00:00 b"
        ));
        // An empty listing is vacuously plain: the managed rule throws for it,
        // and for a listing over twenty thousand lines, before it ever asks.
        assert!(listing(""));
        assert!(listing("\n\n"));
        for mode in [
            "lrwxrwxrwx",
            "hrw-r--r--",
            "crw-r--r--",
            "brw-r--r--",
            "srw-r--r--",
        ] {
            assert!(
                !listing(&format!("{mode} 0 0 12 Jan 1 00:00 unsafe-entry\n")),
                "accepted {mode}"
            );
        }
        // A bad type is found wherever it sits, not only on the first line.
        assert!(!listing(
            "-rw-r--r-- 0 0 1 Jan 1 00:00 a\nlrwxrwxrwx 0 0 2 Jan 1 00:00 b\n-rw-r--r-- 0 0 3 Jan 1 00:00 c"
        ));
    }

    #[test]
    fn a_long_listing_is_answered_in_one_pass() {
        let line = "-rw-r--r-- 0 0 12 Jan 1 00:00 drivers/setup.exe\n";
        let mut big = String::new();
        for _ in 0..20_000 {
            big.push_str(line);
        }
        assert!(listing(&big));
        big.push_str("lrwxrwxrwx 0 0 1 Jan 1 00:00 escape\n");
        assert!(!listing(&big));
    }
}
