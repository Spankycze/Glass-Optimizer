use super::*;
use super::part2::*;

pub(super) fn is_part(unit: u16) -> bool {
    is_letter_or_digit(unit) || matches!(unit, UNDERSCORE | HYPHEN | FULL_STOP)
}

/// `ContainsWholeName`: does `name` sit in `text` with a non-word unit on each
/// side? `executable_suffix` lets a process name keep its `.exe`.
///
/// `None` is the absence of a verdict: the needle reaches outside ASCII, so
/// neither the measured no-fold rule nor a case table the two engines share can
/// say what an ignore-case search does with it.
pub fn whole_name_is_named(text: &[u16], name: &[u16], executable_suffix: bool) -> Option<bool> {
    const STACK_NEEDLE_UNITS: usize = 64;
    let mut stack = [0u16; STACK_NEEDLE_UNITS];
    let needle: Cow<'_, [u16]> = if name.len() <= STACK_NEEDLE_UNITS {
        for (slot, &unit) in stack[..name.len()].iter_mut().zip(name) {
            *slot = ascii_fold(unit)?;
        }
        Cow::Borrowed(&stack[..name.len()])
    } else {
        Cow::Owned(ascii_needle(name)?)
    };
    if units_are_blank(text) || units_are_blank(name) {
        return Some(false);
    }
    whole_name_with_needle(text, needle.as_ref(), executable_suffix)
}

pub(super) fn whole_name_with_needle(text: &[u16], needle: &[u16], executable_suffix: bool) -> Option<bool> {
    let mut offset = 0usize;
    while let Some(at) = find(text, offset, needle) {
        let end = at + needle.len();
        let left = at == 0 || !is_part(text[at - 1]);
        let mut right = end == text.len() || !is_part(text[end]);
        if !right && executable_suffix && matches_ascii_literal_at(text, end, EXECUTABLE_SUFFIX) {
            let after = end + EXECUTABLE_SUFFIX.len();
            right = after == text.len() || !is_part(text[after]);
        }
        if left && right {
            return Some(true);
        }
        offset = at + 1;
    }
    Some(false)
}
