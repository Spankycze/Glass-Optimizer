//! The power plan guard answers three questions about text it was handed.
//!
//! * Which registered Task Scheduler action belongs to this optimizer, so that
//!   deleting or replacing it is allowed at all. The scheduled task names are
//!   shared with anything else on the machine that writes a `cmd.exe` task, and
//!   a wrong answer here removes - or refuses to remove - a stranger's task.
//! * Which line of the guard's own status log proves a completed run. The guard
//!   appends forever; a half-written last record must never read as success.
//! * Whether a BCD setting the guard was asked to delete is still present in
//!   `bcdedit /enum {current}`. The delete already happened; a wrong answer
//!   reports a finished repair that left the platform clock override in place.
//!
//! None of the three launches a process: the caller already holds the XML
//! action values, the status line and the tool output. They are ported because
//! the answers are gates, and a gate is only worth having if one engine decides
//! it. The XML document itself stays with the managed reader, which prohibits
//! DTDs and bounds the document; the byte window over the status file stays
//! managed too, because shipping 16 KB across the boundary to find a newline
//! would move no rule.
//!
//! Every rule here mirrors the managed spelling it replaced, including where
//! the managed code trims: `.NET` trims the documented whitespace set, so the
//! table below is that set and not `[ \t]`.

use crate::tool_output::{all_ascii, ascii_fold, is_ascii_digit};

/// The units the rules name, spelled numerically: `matches!` takes a pattern,
/// and `b'x' as u16` is an expression, so only a literal or a constant path
/// can appear there.
const SPACE: u16 = 0x20;
const TAB: u16 = 0x09;
const CR: u16 = 0x0D;
const LF: u16 = 0x0A;
const QUOTE: u16 = 0x22;
const AMPERSAND: u16 = 0x26;
const PERCENT: u16 = 0x25;
const BANG: u16 = 0x21;
const HYPHEN: u16 = 0x2D;
const LESS: u16 = 0x3C;
const GREATER: u16 = 0x3E;
const CARET: u16 = 0x5E;
const BRACKET_OPEN: u16 = 0x5B;
const BRACKET_CLOSE: u16 = 0x5D;
const PIPE: u16 = 0x7C;
const ZERO: u16 = 0x30;
const ONE: u16 = 0x31;
const THREE: u16 = 0x33;
const HEX_A: u16 = 0x61;
const HEX_F: u16 = 0x66;
const HEX_A_UPPER: u16 = 0x41;
const HEX_F_UPPER: u16 = 0x46;
/// The bit that turns an ASCII upper-case letter into its lower case, which is
/// also the whole of what the production ignore-case comparer folds.
const LOWER_MASK: u16 = 0x20;

/// The white space a caller of this module means, in either spelling:
/// `char.IsWhiteSpace` (which `string.Trim`, `TrimEnd` and
/// `IsNullOrWhiteSpace` consult) and the regex class `\s` are the *same* set of
/// UTF-16 units, measured over every basic-plane code point - `\s` is
/// `[\f\n\r\t\v\x85\p{Z}]` and `\p{Z}` contains the line and paragraph
/// separators U+2028 and U+2029, which `char.IsWhiteSpace` accepts too.
/// A surrogate never qualifies, so the BMP table covers every unit.
pub(crate) fn is_whitespace(unit: u16) -> bool {
    matches!(
        unit,
        0x0009..=0x000D
            | 0x0020
            | 0x0085
            | 0x00A0
            | 0x1680
            | 0x2000..=0x200A
            | 0x2028
            | 0x2029
            | 0x202F
            | 0x205F
            | 0x3000
    )
}

fn is_ascii_hex(unit: u16) -> bool {
    is_ascii_digit(unit) || matches!(unit, HEX_A..=HEX_F | HEX_A_UPPER..=HEX_F_UPPER)
}

/// `Guid.TryParseExact(text, "D", ...)`: thirty-six units of `8-4-4-4-12`
/// hexadecimal with hyphens at the four separators, nothing before or after.
fn guid_exact(text: &[u16]) -> Option<[u16; 36]> {
    const SEPS: [usize; 4] = [8, 13, 18, 23];
    if text.len() != 36 {
        return None;
    }
    let mut canonical = [0u16; 36];
    for (at, &unit) in text.iter().enumerate() {
        if SEPS.contains(&at) {
            if unit != HYPHEN {
                return None;
            }
            canonical[at] = unit;
        } else if is_ascii_hex(unit) {
            canonical[at] = unit | LOWER_MASK;
        } else {
            return None;
        }
    }
    Some(canonical)
}

fn is_empty_guid(canonical: &[u16]) -> bool {
    canonical.iter().all(|&unit| unit == ZERO || unit == HYPHEN)
}

/// `[ \t]*` - the two runs the guard switch pattern allows to be empty.
fn ascii_space_run(text: &[u16], mut at: usize) -> usize {
    while at < text.len() && matches!(text[at], SPACE | TAB) {
        at += 1;
    }
    at
}

/// `[ \t]+` - the same run when the pattern demands at least one.
fn ascii_space_run_required(text: &[u16], at: usize) -> Option<usize> {
    let ended = ascii_space_run(text, at);
    (ended > at).then_some(ended)
}

/// The caller has already established that `needle` is ASCII.
fn ascii_units_equal_at(text: &[u16], at: usize, needle: &[u16]) -> bool {
    at <= text.len()
        && needle.len() <= text.len() - at
        && text[at..at + needle.len()]
            .iter()
            .zip(needle)
            .all(|(&here, &want)| ascii_fold(here) == ascii_fold(want))
}

/// Unit-for-unit equality, no case folding: the caller has already established
/// that `needle` is ASCII, so this is the exact spelling test.
fn ascii_units_exact_at(text: &[u16], at: usize, needle: &[u16]) -> bool {
    at <= text.len()
        && needle.len() <= text.len() - at
        && text[at..at + needle.len()] == *needle
}

fn equals_ascii_units(text: &[u16], needle: &[u16]) -> Option<bool> {
    if needle.is_empty() {
        return Some(false);
    }
    if !all_ascii(needle) {
        return None;
    }
    Some(text.len() == needle.len() && ascii_units_equal_at(text, 0, needle))
}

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

fn trim_units(text: &[u16], both_ends: bool) -> &[u16] {
    let mut start = 0;
    while start < text.len() && is_whitespace(text[start]) {
        start += 1;
    }
    let mut end = text.len();
    if both_ends {
        while end > start && is_whitespace(text[end - 1]) {
            end -= 1;
        }
    }
    &text[start..end]
}

/// The shell metacharacters the managed rule rejects anywhere in the payload.
fn has_shell_meta(text: &[u16]) -> bool {
    text.iter().any(|&unit| {
        matches!(
            unit,
            CR | LF | AMPERSAND | PIPE | LESS | GREATER | CARET | PERCENT | BANG | QUOTE
        )
    })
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

/// The status line the guard appends after a run: `[stamp] OK guid=…
/// repaired=… attempt=…`, anchored at both ends and case sensitive, which is
/// how the managed regex was compiled. Nothing here declines: the pattern is
/// ASCII literals and ranges, so text outside ASCII only ever answers `false`,
/// which is the same answer the managed engine gives for it.
pub(crate) fn status_line_is_successful(
    line: &[u16],
    expected_guid: &[u16],
    complete: bool,
) -> bool {
    if !complete {
        return false;
    }
    if line.iter().all(|&unit| is_whitespace(unit)) {
        return false;
    }
    let Some(expected) = guid_exact(expected_guid) else {
        return false;
    };
    if is_empty_guid(&expected) {
        return false;
    }
    if line.first() != Some(&BRACKET_OPEN) {
        return false;
    }
    let mut content = 1;
    while content < line.len() && !matches!(line[content], BRACKET_CLOSE | CR | LF) {
        content += 1;
    }
    if content - 1 > 100 || content >= line.len() || line[content] != BRACKET_CLOSE {
        return false;
    }
    let at = match literal_units(line, content + 1, b" OK guid=") {
        Some(at) => at,
        None => return false,
    };
    if line.len() < at + 36 {
        return false;
    }
    let Some(reported) = guid_exact(&line[at..at + 36]) else {
        return false;
    };
    let at = match literal_units(line, at + 36, b" repaired=") {
        Some(at) => at,
        None => return false,
    };
    let mut digits = at;
    while digits < line.len() && is_ascii_digit(line[digits]) {
        digits += 1;
    }
    if digits == at || digits - at > 10 {
        return false;
    }
    let at = match literal_units(line, digits, b" attempt=") {
        Some(at) => at,
        None => return false,
    };
    line.len() == at + 1 && matches!(line[at], ONE..=THREE) && reported == expected
}

/// An ordinal literal - the managed pattern was compiled without `IgnoreCase`.
fn literal_units(text: &[u16], at: usize, needle: &[u8]) -> Option<usize> {
    let end = at.checked_add(needle.len())?;
    if end > text.len() {
        return None;
    }
    for (offset, &byte) in needle.iter().enumerate() {
        if text[at + offset] != byte as u16 {
            return None;
        }
    }
    Some(end)
}

/// `Regex.IsMatch(output, @"(?im)^\s*" + Regex.Escape(name) + @"\s+")` - the
/// read-back that proves a BCD value really went away. `^` opens a line after
/// every `\n`, and `Regex.Escape` makes the name literal, which is what a
/// case-insensitive unit-for-unit comparison already is. Both spacing runs use
/// [`is_whitespace`], the one set that `\s` and `char.IsWhiteSpace` share.
///
/// An empty name is a decline, not an answer: `Regex.Escape("")` leaves the
/// pattern `^\s*\s+`, which still matches a line that opens with spacing, and
/// guessing that the caller meant "nothing" would be a different rule.
pub(crate) fn setting_line_present(text: &[u16], name: &[u16]) -> Option<bool> {
    if name.is_empty() || !all_ascii(name) {
        return None;
    }
    let mut at = 0usize;
    loop {
        let mut cursor = at;
        while cursor < text.len() && is_whitespace(text[cursor]) {
            cursor += 1;
        }
        if ascii_units_equal_at(text, cursor, name) {
            let after = cursor + name.len();
            if after < text.len() && is_whitespace(text[after]) {
                return Some(true);
            }
        }
        if at >= text.len() {
            return Some(false);
        }
        match text[at..].iter().position(|&unit| unit == b'\n' as u16) {
            Some(offset) => at += offset + 1,
            None => return Some(false),
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn units(text: &str) -> Vec<u16> {
        text.encode_utf16().collect()
    }

    const HOST: &str = "C:\\Program Files\\Spankyho Optimizer\\SpankyhoOptimizer.RuntimeHost.exe";
    const SCRIPT: &str = "C:\\ProgramData\\SpankyhoOptimizer\\power-plan-guard.cmd";
    const FLAG: &str = "--power-plan-guard";
    const GUID: &str = "12345678-1234-5678-1234-567812345678";

    fn owned(arguments: &str) -> Option<Option<String>> {
        owned_exec_guid(&units(HOST), &units(HOST), &units(arguments), &units(FLAG))
            .map(|answer| answer.map(|guid| String::from_utf16(&guid).unwrap()))
    }

    /// One full scheduled run: the mode flag plus the six values the guard reads.
    fn guard_arguments(separator: &str) -> String {
        format!("{FLAG}{separator}{GUID}{separator}16{separator}5{separator}10{separator}8{separator}20")
    }

    #[test]
    fn the_guard_payload_is_ours_and_reports_the_guid() {
        assert_eq!(owned(&guard_arguments(" ")), Some(Some(GUID.to_lowercase())));
    }

    #[test]
    fn tabs_and_leading_spacing_are_still_the_same_run() {
        assert_eq!(
            owned(&format!("  {}", guard_arguments("\t"))),
            Some(Some(GUID.to_lowercase()))
        );
    }

    #[test]
    fn the_mode_flag_is_matched_exactly_and_never_as_a_prefix() {
        // The managed proof is a case-sensitive pattern and only the spelling the
        // application emits is ours, so a case variant must not win the right to
        // replace the task. The host binary itself still recognises it.
        assert_eq!(owned(&guard_arguments(" ").to_uppercase()), Some(None));
        // A longer switch that only starts with the flag is a different mode.
        assert_eq!(
            owned(&format!("--power-plan-guard-x {GUID} 16 5 10 8 20")),
            Some(None)
        );
        // And a flag without the separating space has no parameters at all.
        assert_eq!(owned(&format!("{FLAG}{GUID} 16 5 10 8 20")), Some(None));
    }

    #[test]
    fn a_foreign_command_or_the_retired_cmd_task_is_not_ours() {
        assert_eq!(
            owned_exec_guid(
                &units(SCRIPT),
                &units(HOST),
                &units(&guard_arguments(" ")),
                &units(FLAG)
            ),
            Some(None)
        );
        assert_eq!(owned("/D /S /C \"\"{SCRIPT}\""), Some(None));
        assert_eq!(owned(&format!("\"{HOST}\" {GUID} 16 5 10 8 20")), Some(None));
    }

    #[test]
    fn shell_meta_and_a_second_command_are_not_ours() {
        assert_eq!(
            owned(&format!("{} & del x", guard_arguments(" "))),
            Some(None)
        );
        assert_eq!(
            owned(&format!("{FLAG} {} 16 5 10 8 20", GUID.replace('-', "%"))),
            Some(None)
        );
    }

    #[test]
    fn the_parameter_run_is_exactly_six_values() {
        assert_eq!(owned(FLAG), Some(None));
        assert_eq!(
            owned(&format!("{FLAG} {GUID} 16 5 10 8")),
            Some(None),
            "a missing profile value is not a guard run"
        );
        assert_eq!(
            owned(&format!("{FLAG} {GUID} 16 5 10 8 20 25")),
            Some(None),
            "an extra parameter is somebody else's command"
        );
    }

    #[test]
    fn parameters_beyond_the_contract_must_be_decimal() {
        // The CMD guard passed hexadecimal duplicates of every value; the native
        // contract states each value once, so hex letters are no longer ours.
        assert_eq!(owned(&format!("{FLAG} {GUID} 16 5 10 8 20")), Some(Some(GUID.to_lowercase())));
        assert_eq!(owned(&format!("{FLAG} {GUID} 1f 5 10 8 20")), Some(None));
        assert_eq!(owned(&format!("{FLAG} {GUID} 16 5 10 8 -20")), Some(None));
        assert_eq!(owned(&format!("{FLAG} {GUID} 16 5 10 8 \"\"")), Some(None));
    }

    #[test]
    fn a_guid_shape_that_is_not_a_guid_is_not_ours() {
        assert_eq!(owned(&format!("{FLAG} not-a-guid 16 5 10 8 20")), Some(None));
        assert_eq!(owned(&format!("{FLAG} {GUID}x 16 5 10 8 20")), Some(None));
    }

    #[test]
    fn a_host_path_or_flag_outside_ascii_declines_instead_of_answering() {
        assert_eq!(
            owned_exec_guid(
                &units("C:\\ProgramData\u{a0}\\RuntimeHost.exe"),
                &units("C:\\ProgramData\u{a0}\\RuntimeHost.exe"),
                &units(&guard_arguments(" ")),
                &units(FLAG)
            ),
            None
        );
        assert_eq!(
            owned_exec_guid(&units(HOST), &units(HOST), &units(&guard_arguments(" ")), &units("--guard\u{a0}")),
            None
        );
    }

    #[test]
    fn success_needs_a_complete_record_and_the_expected_guid() {
        let line = format!("[24.11.2026 07:00:00] OK guid={GUID} repaired=2 attempt=1");
        assert!(status_line_is_successful(
            &units(&line),
            &units(GUID.to_uppercase().as_str()),
            true
        ));
        assert!(!status_line_is_successful(
            &units(&line),
            &units(GUID),
            false
        ));
        assert!(!status_line_is_successful(
            &units(&line),
            &units("00000000-0000-0000-0000-000000000000"),
            true
        ));
    }

    #[test]
    fn a_partial_or_retailored_line_is_not_success() {
        let ok = format!("[x] OK guid={GUID} repaired=2 attempt=1");
        assert!(status_line_is_successful(&units(&ok), &units(GUID), true));
        for tail in [
            " repaired=2 attempt=1 ",
            " repaired=01234567890 attempt=1",
            " repaired=2 attempt=4",
            " repaired=2 attempt=0",
            " repaired= attempt=1",
            " repaired=2 attempts=1",
        ] {
            let line = format!("[x] OK guid={GUID}{tail}");
            assert!(
                !status_line_is_successful(&units(&line), &units(GUID), true),
                "tail {tail:?}"
            );
        }
    }

    #[test]
    fn the_stamp_window_is_one_hundred_units_and_stops_at_the_bracket() {
        let stamp = "a".repeat(100);
        let line = format!("[{stamp}] OK guid={GUID} repaired=1 attempt=3");
        assert!(status_line_is_successful(&units(&line), &units(GUID), true));
        let line = format!("[{}a] OK guid={GUID} repaired=1 attempt=3", "a".repeat(100));
        assert!(!status_line_is_successful(
            &units(&line),
            &units(GUID),
            true
        ));
        let line = format!("[a\nb] OK guid={GUID} repaired=1 attempt=3");
        assert!(!status_line_is_successful(
            &units(&line),
            &units(GUID),
            true
        ));
    }

    #[test]
    fn a_blank_line_or_a_non_canonical_expectation_answers_no() {
        assert!(!status_line_is_successful(
            &units("\u{a0}"),
            &units(GUID),
            true
        ));
        assert!(!status_line_is_successful(
            &units("x"),
            &units("{12345678-1234-5678-1234-567812345678}"),
            true
        ));
    }

    #[test]
    fn the_bcd_read_back_finds_the_setting_only_as_a_line_head() {
        let text = "Some Latin text\r\n    disabledynamictick   Yes\r\nother\r\n";
        assert_eq!(
            setting_line_present(&units(text), &units("DisabledynamicTick")),
            Some(true)
        );
        let text = "identifier {current}\r\nother\r\n";
        assert_eq!(
            setting_line_present(&units(text), &units("current")),
            Some(false)
        );
        // A value-less line still ends in spacing, so the rule reads it as
        // present; the managed regex has no stricter requirement.
        let text = "description  x\r\n";
        assert_eq!(
            setting_line_present(&units(text), &units("description")),
            Some(true)
        );
        let text = "description\r\n";
        assert_eq!(
            setting_line_present(&units(text), &units("description")),
            Some(true)
        );
        let text = "description";
        assert_eq!(
            setting_line_present(&units(text), &units("description")),
            Some(false)
        );
    }

    #[test]
    fn the_bcd_spacing_is_the_one_set_trim_and_regex_share() {
        // Measured unit by unit over the basic plane: `\s` is
        // `[\f\n\r\t\v\x85\p{Z}]`, so U+205F (Zs), U+2028 (Zl) and U+2029 (Zp)
        // all space the name off, exactly as `char.IsWhiteSpace` does.
        for sep in ['\u{205f}', '\u{2028}', '\u{2029}', '\u{a0}', '\u{1680}'] {
            let text = format!("\u{3000}useplatformclock{sep}\r\nYes");
            assert_eq!(
                setting_line_present(&units(&text), &units("useplatformclock")),
                Some(true),
                "separator {:X}",
                sep as u32
            );
        }
        let text = "\u{3000}useplatformclock\u{200b}\r\nYes";
        assert_eq!(
            setting_line_present(&units(text), &units("useplatformclock")),
            Some(false)
        );
    }

    #[test]
    fn a_non_ascii_setting_name_declines() {
        assert_eq!(
            setting_line_present(&units("x\r\n"), &units("p\u{159}\u{00ed}kaz")),
            None
        );
    }

    #[test]
    fn an_empty_setting_name_is_not_an_answer() {
        assert_eq!(setting_line_present(&units("  x\r\n"), &[]), None);
    }
}
