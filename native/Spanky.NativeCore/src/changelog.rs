//! Bundled changelog policies. Text stays UTF-16 (including NUL and lone
//! surrogates); the managed boundary owns file I/O and UTF-8 decoding.

use crate::net_semantics::is_cs_whitespace;

use std::cmp::Ordering;


#[derive(Clone, Copy, PartialEq, Eq)]
enum Mode {
    Preview,
    Full,
    Index,
    Detail,
}

#[derive(Default)]
struct Detail {
    bullet: Option<Vec<u16>>,
    first: Option<Vec<u16>>,
}

struct Section {
    title: Vec<u16>,
    body: Vec<u16>,
    version: Option<[i32; 3]>,
    position: i32,
    start: i32,
    end: i32,
}

pub struct Changelog {
    mode: Mode,
    limit: usize,
    entries: Vec<Section>,
    current: Option<Section>,
    detail: Detail,
    fed: bool,
    finished: bool,
    byte_end: i32,
}

/// LPWStr is borrowed for this call only; length is in UTF-16 units.
#[repr(C)]
pub struct ChangelogInput {
    text: *const u16,
    length: i32,
    line_start: i32,
    following: i32,
}

// Managed RustNativeCore.ChangelogInput mirrors this layout field by field.
const _: () = assert!(std::mem::size_of::<ChangelogInput>() == 24);

/// Borrowed result slices are valid until destroy; no NUL termination contract.
#[repr(C)]
pub struct ChangelogEntry {
    title: *const u16,
    body: *const u16,
    title_length: i32,
    body_length: i32,
    major: i32,
    minor: i32,
    build: i32,
    position: i32,
    body_start: i32,
    body_end: i32,
}

// Managed RustNativeCore.ChangelogEntry mirrors this layout field by field.
const _: () = assert!(std::mem::size_of::<ChangelogEntry>() == 48);

mod part1;
mod part2;

#[allow(unused_imports)]
pub use part1::{spanky_changelog_create, spanky_changelog_feed};
#[allow(unused_imports)]
pub use part2::{spanky_changelog_destroy, spanky_changelog_finish, spanky_changelog_get};
#[cfg(test)]
mod tests;
