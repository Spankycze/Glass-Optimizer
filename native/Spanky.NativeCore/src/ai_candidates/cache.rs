use super::priority::priority_text;
use super::text::ordinal_equal;
use super::MAX_PROCESSES;

#[repr(C)]
pub struct PageCacheEntry {
    pub(crate) section: *const u16,
    pub(crate) updated: i64,
    pub(crate) section_len: i32,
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

/// The two sections the caller is looking at, with the length flag that says
/// whether a missing name (-1) or an empty name (0) is meant.
struct PageCacheSkip<'a> {
    current: &'a [u16],
    current_len: i32,
    target: &'a [u16],
    target_len: i32,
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
    if !page_cache_arguments_ok(entries, count, output, current_len, target_len) {
        return -1;
    }
    let Some(current) = priority_text(current, current_len.max(0) as u32) else {
        return -1;
    };
    let Some(target) = priority_text(target, target_len.max(0) as u32) else {
        return -1;
    };
    let entries = std::slice::from_raw_parts(entries, count as usize);
    if !page_cache_sections_ok(entries) {
        return -1;
    }
    let skip = PageCacheSkip {
        current,
        current_len,
        target,
        target_len,
    };
    let eligible = |entry: &PageCacheEntry| page_cache_eligible(entry, &skip);
    let available = entries.iter().filter(|entry| eligible(entry)).count() as i32;
    let selected_count = desired.min(available);
    if selected_count as u32 > capacity {
        return -1;
    }
    let mut previous: Option<usize> = None;
    for selected in 0..selected_count as usize {
        let Some(oldest) = page_cache_oldest(entries, &eligible, previous) else {
            return -1;
        };
        *output.add(selected) = oldest as i32;
        previous = Some(oldest);
    }
    selected_count
}

fn page_cache_arguments_ok(
    entries: *const PageCacheEntry,
    count: i32,
    output: *mut i32,
    current_len: i32,
    target_len: i32,
) -> bool {
    !(count < 0
        || count as usize > MAX_PROCESSES
        || entries.is_null()
        || !entries.is_aligned()
        || output.is_null()
        || !output.is_aligned()
        || current_len < -1
        || target_len < -1)
}

fn page_cache_sections_ok(entries: &[PageCacheEntry]) -> bool {
    entries.iter().all(page_cache_section_readable)
}

fn page_cache_section_readable(entry: &PageCacheEntry) -> bool {
    if entry.section_len < -1 {
        return false;
    }
    // SAFETY: the caller promised one readable name per announced entry.
    let section = unsafe { priority_text(entry.section, entry.section_len.max(0) as u32) };
    section.is_some()
}

fn page_cache_eligible(entry: &PageCacheEntry, skip: &PageCacheSkip<'_>) -> bool {
    // SAFETY: page_cache_sections_ok already accepted every announced name.
    let section = unsafe { priority_text(entry.section, entry.section_len.max(0) as u32) };
    let Some(section) = section else {
        return false;
    };
    let missing = entry.section_len == -1;
    let is_current = missing == (skip.current_len == -1) && ordinal_equal(section, skip.current);
    let is_target = missing == (skip.target_len == -1) && ordinal_equal(section, skip.target);
    !is_current && !is_target
}

fn page_cache_oldest(
    entries: &[PageCacheEntry],
    eligible: &dyn Fn(&PageCacheEntry) -> bool,
    previous: Option<usize>,
) -> Option<usize> {
    let mut oldest: Option<usize> = None;
    for (index, entry) in entries.iter().enumerate() {
        if !eligible(entry) {
            continue;
        }
        if previous.is_some_and(|p| page_cache_not_after(entry, &entries[p], index, p)) {
            continue;
        }
        if oldest.is_none_or(|p| page_cache_precedes(entry, &entries[p], index, p)) {
            oldest = Some(index);
        }
    }
    oldest
}

fn page_cache_not_after(
    entry: &PageCacheEntry,
    previous: &PageCacheEntry,
    index: usize,
    previous_index: usize,
) -> bool {
    entry.updated < previous.updated
        || (entry.updated == previous.updated && index <= previous_index)
}

fn page_cache_precedes(
    entry: &PageCacheEntry,
    oldest: &PageCacheEntry,
    index: usize,
    oldest_index: usize,
) -> bool {
    entry.updated < oldest.updated || (entry.updated == oldest.updated && index < oldest_index)
}
