//! Shared evidence-buffer parsing for the AI journal FFI: the `JournalEvidence`
//! layout the managed `RustNativeCore.JournalEvidence` mirrors, plus the UTF-16
//! text, comparison and whitespace helpers every journal export validates with.

use crate::net_semantics::is_cs_whitespace;

#[repr(C)]
pub struct JournalEvidence {
    pub(super) kind: *const u16,
    pub(super) mutation: *const u16,
    pub(super) phase: *const u16,
    pub(super) kind_len: i32,
    pub(super) mutation_len: i32,
    pub(super) phase_len: i32,
    pub(super) original_start: i32,
    pub(super) managed: u8,
    pub(super) sleeping: u8,
    pub(super) verification_present: u8,
    pub(super) original_task_enabled: i8,
}

// Managed RustNativeCore.JournalEvidence mirrors this layout field by field.
const _: () = assert!(std::mem::size_of::<JournalEvidence>() == 48);

pub(super) unsafe fn text<'a>(ptr: *const u16, len: i32) -> Option<&'a [u16]> {
    if !(-1..=32768).contains(&len) {
        return None;
    }
    if len <= 0 {
        return Some(&[]);
    }
    if ptr.is_null() || !ptr.is_aligned() {
        return None;
    }
    Some(std::slice::from_raw_parts(ptr, len as usize))
}

pub(super) fn eq(text: &[u16], expected: &str, ignore_case: bool) -> bool {
    text.len() == expected.len()
        && text.iter().copied().zip(expected.bytes()).all(|(a, b)| {
            if ignore_case {
                a <= 0x7f && (a as u8).eq_ignore_ascii_case(&b)
            } else {
                a == b as u16
            }
        })
}

pub(super) fn whitespace(value: &[u16]) -> bool {
    value
        .iter()
        .all(|&u| char::from_u32(u as u32).is_some_and(is_cs_whitespace))
}

pub(super) unsafe fn evidence<'a>(ptr: *const JournalEvidence) -> Option<&'a JournalEvidence> {
    if ptr.is_null() || !ptr.is_aligned() {
        return None;
    }
    let e = &*ptr;
    if e.managed > 1
        || e.sleeping > 1
        || e.verification_present > 1
        || !(-1..=1).contains(&e.original_task_enabled)
    {
        return None;
    }
    Some(e)
}
