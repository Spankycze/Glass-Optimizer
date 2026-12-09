//! Whether a BCD setting the guard deleted is still present in
//! `bcdedit /enum {current}` - the read-back that proves the repair.

use crate::tool_output::all_ascii;

use super::text::{ascii_units_equal_at, is_whitespace};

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
