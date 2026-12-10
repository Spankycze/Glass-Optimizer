use super::*;

/// `StartupMatches` over one startup entry. `names` is the launcher's process
/// list, one name to a LF-separated line, which is how the caller's table
/// reaches the core.
///
/// A refusal is collected rather than returned: the managed loop stops at the
/// first name that matches, so a name this codec cannot answer only matters
/// when nothing later on matches either. A match is the answer even beside an
/// unanswered name; a miss with an unanswered name beside it is no answer, and
/// the entry goes back to the managed rule whole.
pub fn startup_matches(
    launcher: &[u16],
    names: &[u16],
    entry: &[u16],
    command: &[u16],
) -> Option<bool> {
    let mut declined = false;
    for (text, name) in [(entry, launcher), (command, launcher)] {
        match whole_name_is_named(text, name, false) {
            Some(true) => return Some(true),
            Some(false) => {}
            None => declined = true,
        }
    }
    for name in names.split(|&unit| unit == LINE_FEED) {
        if GENERIC_PROCESS_NAMES
            .iter()
            .any(|literal| equals_ascii_literal(name, literal) == Some(true))
        {
            continue;
        }
        match whole_name_is_named(command, name, true) {
            Some(true) => return Some(true),
            Some(false) => {}
            None => declined = true,
        }
    }
    if declined {
        return None;
    }
    Some(false)
}

/// The next window that reads as the needle, starting at or after `from`.
pub(super) fn find(text: &[u16], from: usize, needle: &[u16]) -> Option<usize> {
    if text.len() < needle.len() || from + needle.len() > text.len() {
        return None;
    }
    (from..text.len() - needle.len() + 1).find(|&at| matches_ascii_at(text, at, needle))
}
