//! UI page-cache eviction: oldest unpinned sections first, pinned names by ordinal.

use super::priority::priority_text;
use super::text::ordinal_equal;
use super::MAX_PROCESSES;

#[repr(C)]
pub struct PageCacheEntry {
    pub(super) section: *const u16,
    pub(super) updated: i64,
    pub(super) section_len: i32,
}

// Managed RustNativeCore.PageCacheEntry mirrors this layout field by field.
const _: () = assert!(std::mem::size_of::<PageCacheEntry>() == 24);

#[no_mangle]
pub extern "C" fn spanky_ui_page_cache_capacity(
    count: i32,
    max_pages: i32,
    max_evictions: i32,
) -> i32 {
    if count <= max_pages || max_evictions <= 0 {
        return 0;
    }
    count.wrapping_sub(max_pages).min(max_evictions).min(count)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ui_page_cache_evictions(
    entries: *const PageCacheEntry,
    count: i32,
    current: *const u16,
    current_len: i32,
    target: *const u16,
    target_len: i32,
    max_pages: i32,
    max_evictions: i32,
    output: *mut i32,
    capacity: u32,
) -> i32 {
    let desired = spanky_ui_page_cache_capacity(count, max_pages, max_evictions);
    if desired <= 0 {
        return desired;
    }
    if !arguments_readable(entries, count, current_len, target_len, output) {
        return -1;
    }
    let Some(pinned) = pinned_sections(current, current_len, target, target_len) else {
        return -1;
    };
    let entries = std::slice::from_raw_parts(entries, count as usize);
    if !sections_readable(entries) {
        return -1;
    }
    let available = entries
        .iter()
        .filter(|entry| is_evictable(entry, pinned))
        .count() as i32;
    let selected_count = desired.min(available);
    if selected_count as u32 > capacity {
        return -1;
    }
    evict_oldest(entries, selected_count as usize, pinned, output)
}

fn arguments_readable(
    entries: *const PageCacheEntry,
    count: i32,
    current_len: i32,
    target_len: i32,
    output: *mut i32,
) -> bool {
    count >= 0
        && count as usize <= MAX_PROCESSES
        && !entries.is_null()
        && entries.is_aligned()
        && !output.is_null()
        && output.is_aligned()
        && current_len >= -1
        && target_len >= -1
}

/// A section that must survive eviction; `absent` carries the `-1` length marker.
#[derive(Clone, Copy)]
struct PinnedSection<'a> {
    name: &'a [u16],
    absent: bool,
}

unsafe fn pinned_sections<'a>(
    current: *const u16,
    current_len: i32,
    target: *const u16,
    target_len: i32,
) -> Option<[PinnedSection<'a>; 2]> {
    let current_name = priority_text(current, current_len.max(0) as u32)?;
    let target_name = priority_text(target, target_len.max(0) as u32)?;
    Some([
        PinnedSection {
            name: current_name,
            absent: current_len == -1,
        },
        PinnedSection {
            name: target_name,
            absent: target_len == -1,
        },
    ])
}

unsafe fn section_text<'a>(entry: &PageCacheEntry) -> Option<&'a [u16]> {
    priority_text(entry.section, entry.section_len.max(0) as u32)
}

unsafe fn sections_readable(entries: &[PageCacheEntry]) -> bool {
    entries
        .iter()
        .all(|entry| entry.section_len >= -1 && section_text(entry).is_some())
}

fn is_evictable(entry: &PageCacheEntry, pinned: [PinnedSection<'_>; 2]) -> bool {
    let Some(section) = (unsafe { section_text(entry) }) else {
        return false;
    };
    let absent = entry.section_len == -1;
    !pinned
        .iter()
        .any(|pin| absent == pin.absent && ordinal_equal(section, pin.name))
}

unsafe fn evict_oldest(
    entries: &[PageCacheEntry],
    selected_count: usize,
    pinned: [PinnedSection<'_>; 2],
    output: *mut i32,
) -> i32 {
    let mut previous: Option<usize> = None;
    for selected in 0..selected_count {
        let Some(oldest) = oldest_after(entries, previous, pinned) else {
            return -1;
        };
        *output.add(selected) = oldest as i32;
        previous = Some(oldest);
    }
    selected_count as i32
}

/// Oldest evictable entry ordered by `(updated, index)` after `previous`.
fn oldest_after(
    entries: &[PageCacheEntry],
    previous: Option<usize>,
    pinned: [PinnedSection<'_>; 2],
) -> Option<usize> {
    let mut oldest: Option<usize> = None;
    for (index, entry) in entries.iter().enumerate() {
        if !is_evictable(entry, pinned) {
            continue;
        }
        let key = (entry.updated, index);
        if previous.is_some_and(|p| key <= (entries[p].updated, p)) {
            continue;
        }
        if oldest.is_none_or(|o| key < (entries[o].updated, o)) {
            oldest = Some(index);
        }
    }
    oldest
}
