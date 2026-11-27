//! Reads the executable a Windows Run entry actually starts.
//!
//! `StartupManagerService.ExecutableOf` turns a `HKCU\...\Run` value into the
//! one file whose missing status the startup list may report. The two steps it
//! takes before that decision - substituting the environment block the way the
//! shell would, and finding where the executable ends inside an unquoted
//! `C:\Program Files\...` command line - are unit arithmetic over text the
//! caller already holds, so they live here. The filesystem-shaped guards behind
//! them (`Path.IsPathFullyQualified`, the extension check, the UNC refusal)
//! stay with the caller: they are rules about paths, not about this text.
//!
//! The expansion is the same Win32 call `Environment.ExpandEnvironmentVariables`
//! makes, with the same growth loop it uses - a 128-unit first buffer, retry
//! while the reported size exceeds the capacity, and the returned length
//! counting the terminator. A call that answers zero is where the managed
//! version raises, so this one refuses and the caller keeps its own path.
//!
//! `None` is no verdict and happens for text the boundary cannot carry (NUL) or
//! a character whose case fold the two engines could read differently, which is
//! also every surrogate unit - the `.exe` search is an ordinal-ignore-case one,
//! and the answer has to survive as UTF-8.

use crate::tool_output::{characters_are_provable, literal};
use crate::upgrade_table::{is_space, trim};
use windows::core::PCWSTR;
use windows::Win32::System::Environment::ExpandEnvironmentStringsW;

const QUOTE: u16 = 0x0022;
const PERCENT: u16 = 0x0025;
const EXECUTABLE_SUFFIX: &str = ".exe";
const SUFFIX_WIDTH: usize = 4;
/// The stack buffer `ExpandEnvironmentVariablesCore` starts its growth loop on.
const INITIAL_CAPACITY: usize = 128;
/// A command line this long is not a Run value, and a destination buffer this
/// large is not worth reserving for one.
const EXPANSION_LIMIT: usize = 32_767;

/// `ExecutableOf` up to the point where its path guards begin.
///
/// `Some(Some(text))` is the candidate the managed scan pulled out, `Some(None)`
/// is its `return null` - relative, unresolvable, or malformed enough that no
/// direct executable is named - and `None` is this codec's own refusal.
pub fn executable_candidate(command: &[u16]) -> Option<Option<String>> {
    if command.contains(&0) || command.len() > EXPANSION_LIMIT {
        return None;
    }
    let trimmed = trim(command);
    if trimmed.is_empty() {
        return Some(None);
    }
    if trimmed.len() < EXPANSION_LIMIT && !trimmed.contains(&PERCENT) {
        parse_candidate(trimmed)
    } else {
        let expanded = expand_variables(trimmed)?;
        parse_candidate(&expanded)
    }
}

fn parse_candidate(expanded: &[u16]) -> Option<Option<String>> {
    if !characters_are_provable(expanded) {
        return None;
    }
    let found = match quoted_branch(expanded) {
        Some(decision) => decision,
        None => unquoted_branch(expanded),
    };
    Some(found.map(String::from_utf16_lossy))
}

/// `Environment.ExpandEnvironmentVariables`, as the units it hands back.
fn expand_variables(source: &[u16]) -> Option<Vec<u16>> {
    let mut wanted = Vec::with_capacity(source.len() + 1);
    wanted.extend_from_slice(source);
    wanted.push(0);
    let mut capacity = INITIAL_CAPACITY;
    loop {
        if capacity > EXPANSION_LIMIT {
            return None;
        }
        let mut buffer: Vec<u16> = vec![0; capacity];
        let reported = unsafe {
            ExpandEnvironmentStringsW(PCWSTR(wanted.as_ptr()), Some(buffer.as_mut_slice()))
        } as usize;
        if reported > capacity {
            capacity = reported;
            continue;
        }
        if reported == 0 {
            // The managed call turns the last error into an exception here, so
            // the text stays where the exception is already handled.
            return None;
        }
        buffer.truncate(reported - 1);
        return Some(buffer);
    }
}

/// The quoted branch: a path in leading quotes, and either nothing or whitespace
/// behind the closing one. The outer `None` says only that the command is not
/// quoted, so the other branch decides.
fn quoted_branch(expanded: &[u16]) -> Option<Option<&[u16]>> {
    if expanded.first() != Some(&QUOTE) {
        return None;
    }
    // `IndexOf('"', 1)`; a missing closing quote is the managed `-1`, which its
    // own `closing <= 1` test reads as no executable.
    let closing = match expanded[1..].iter().position(|&unit| unit == QUOTE) {
        Some(quote_at) => quote_at + 1,
        None => return Some(None),
    };
    if closing <= 1 || (closing + 1 < expanded.len() && !is_space(expanded[closing + 1])) {
        return Some(None);
    }
    Some(Some(&expanded[1..closing]))
}

/// The unquoted branch: the first `.exe` that ends on the text or on whitespace,
/// scanning past every `.exe` that only looks like one. `None` is the managed
/// `return null` for a command that names no such boundary.
fn unquoted_branch(expanded: &[u16]) -> Option<&[u16]> {
    let mut ending = 0usize;
    loop {
        let at = next_literal(expanded, ending, EXECUTABLE_SUFFIX)?;
        let after = at + SUFFIX_WIDTH;
        if after == expanded.len() || is_space(expanded[after]) {
            return Some(&expanded[..after]);
        }
        ending = after;
    }
}

/// `String.IndexOf(value, ending, StringComparison.OrdinalIgnoreCase)`, so the
/// scan may restart inside the match it just rejected.
fn next_literal(units: &[u16], at: usize, needle: &str) -> Option<usize> {
    (at..units.len()).find(|&start| literal(units, start, needle).is_some())
}

#[cfg(test)]
mod tests {
    use super::*;

    fn units(text: &str) -> Vec<u16> {
        text.encode_utf16().collect()
    }

    fn candidate(text: &str) -> Option<Option<String>> {
        executable_candidate(&units(text))
    }

    #[test]
    fn a_quoted_target_ends_where_its_closing_quote_does() {
        let quoted = candidate("\"C:\\Program Files\\Notion\\Notion.exe\" --processStart x");
        assert_eq!(
            quoted.unwrap().as_deref(),
            Some("C:\\Program Files\\Notion\\Notion.exe")
        );
    }

    #[test]
    fn a_quoted_target_followed_by_text_is_not_an_executable() {
        assert_eq!(
            candidate("\"C:\\Notion.exe\"extra").unwrap(),
            None,
            "the managed scan refuses a non-whitespace tail"
        );
        assert_eq!(
            candidate("\"").unwrap(),
            None,
            "an unterminated quote is refused the same way"
        );
        assert_eq!(candidate("\"\"").unwrap(), None, "an empty path is refused");
    }

    #[test]
    fn an_unquoted_command_stops_at_the_executable_boundary_not_the_first_space() {
        let plain = candidate("C:\\Program Files\\Notion\\Notion.exe");
        assert_eq!(
            plain.unwrap().as_deref(),
            Some("C:\\Program Files\\Notion\\Notion.exe")
        );
        let spaced = candidate("C:\\Program Files\\Notion\\Notion.exe --processStart Notion.exe");
        assert_eq!(
            spaced.unwrap().as_deref(),
            Some("C:\\Program Files\\Notion\\Notion.exe")
        );
        // A directory whose name ends in `.exes` is not a boundary, and neither
        // is a file that only carries `.exe` inside its name.
        let tricky = candidate("C:\\Tools\\.exes\\helper.exe");
        assert_eq!(
            tricky.unwrap().as_deref(),
            Some("C:\\Tools\\.exes\\helper.exe")
        );
    }

    #[test]
    fn a_command_naming_no_executable_boundary_answers_the_null_verdict() {
        assert_eq!(candidate("notion").unwrap(), None);
        assert_eq!(candidate("C:\\Tools\\Notion.exee").unwrap(), None);
        assert_eq!(candidate("   \u{a0}").unwrap(), None, "whitespace alone");
    }

    #[test]
    fn the_environment_block_is_substituted_before_the_scan() {
        let program_files = std::env::var("ProgramFiles").expect("the test runs on Windows");
        let expected = format!("{program_files}\\Notion\\Notion.exe");
        let resolved = candidate("%ProgramFiles%\\Notion\\Notion.exe --flag")
            .expect("the expansion is provable");
        assert_eq!(resolved.as_deref(), Some(expected.as_str()));
        // A name the block does not carry stays exactly as the shell leaves it.
        let unknown = candidate("%SPANKY_NOT_SET%\\C:\\Notion.exe");
        assert_eq!(
            unknown.unwrap().as_deref(),
            Some("%SPANKY_NOT_SET%\\C:\\Notion.exe")
        );
    }

    #[test]
    fn surrounding_whitespace_is_trimmed_before_expansion() {
        let padded = candidate("  \"C:\\Notion.exe\"  ");
        assert_eq!(padded.unwrap().as_deref(), Some("C:\\Notion.exe"));
    }

    #[test]
    fn text_the_boundary_or_the_fold_model_cannot_carry_is_no_verdict() {
        assert_eq!(candidate("C:\\Not\u{0}ion.exe"), None);
        let mut half = units("C:\\Program Files\\Notion.exe");
        half.push(0xD800);
        assert_eq!(executable_candidate(&half), None);
        assert_eq!(
            candidate(&format!("{}\\Notion.EXE", "\u{130}")),
            None,
            "a fold-uncertain unit makes the case-insensitive suffix search unsure"
        );
    }
}
