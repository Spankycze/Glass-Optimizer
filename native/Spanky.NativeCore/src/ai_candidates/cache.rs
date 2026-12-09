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
    if count < 0
        || count as usize > MAX_PROCESSES
        || entries.is_null()
        || !entries.is_aligned()
        || output.is_null()
        || !output.is_aligned()
        || current_len < -1
        || target_len < -1
    {
        return -1;
    }
    let (Some(current), Some(target)) = (
        priority_text(current, current_len.max(0) as u32),
        priority_text(target, target_len.max(0) as u32),
    ) else {
        return -1;
    };
    let entries = std::slice::from_raw_parts(entries, count as usize);
    for entry in entries {
        if entry.section_len < -1
            || priority_text(entry.section, entry.section_len.max(0) as u32).is_none()
        {
            return -1;
        }
    }
    let eligible = |entry: &PageCacheEntry| {
        let Some(section) = priority_text(entry.section, entry.section_len.max(0) as u32) else {
            return false;
        };
        !((entry.section_len == -1) == (current_len == -1) && ordinal_equal(section, current))
            && !((entry.section_len == -1) == (target_len == -1) && ordinal_equal(section, target))
    };
    let selected_count = desired.min(entries.iter().filter(|entry| eligible(entry)).count() as i32);
    if selected_count as u32 > capacity {
        return -1;
    }
    let mut previous: Option<usize> = None;
    for selected in 0..selected_count as usize {
        let mut oldest: Option<usize> = None;
        for (index, entry) in entries.iter().enumerate() {
            if !eligible(entry) {
                continue;
            }
            if previous.is_some_and(|p| {
                entry.updated < entries[p].updated
                    || (entry.updated == entries[p].updated && index <= p)
            }) {
                continue;
            }
            if oldest.is_none_or(|p| {
                entry.updated < entries[p].updated
                    || (entry.updated == entries[p].updated && index < p)
            }) {
                oldest = Some(index);
            }
        }
        let Some(oldest) = oldest else {
            return -1;
        };
        *output.add(selected) = oldest as i32;
        previous = Some(oldest);
    }
    selected_count
}
