use super::super::cache::*;
use super::units;

fn entry(section: &[u16], updated: i64, section_len: i32) -> PageCacheEntry {
    PageCacheEntry {
        section: section.as_ptr(),
        updated,
        section_len,
    }
}

#[test]
fn the_page_cache_capacity_only_counts_pages_above_the_limit() {
    assert_eq!(spanky_ui_page_cache_capacity(10, 10, 5), 0);
    assert_eq!(spanky_ui_page_cache_capacity(12, 10, 5), 2);
    // The eviction budget caps the answer.
    assert_eq!(spanky_ui_page_cache_capacity(20, 10, 3), 3);
    assert_eq!(spanky_ui_page_cache_capacity(12, 10, 0), 0);
    assert_eq!(spanky_ui_page_cache_capacity(12, 10, -1), 0);
}

#[test]
fn page_cache_evictions_pick_the_oldest_eligible_entries() {
    let sections = [
        units("Alpha"),
        units("Beta"),
        units("Gamma"),
        units("Delta"),
    ];
    let entries = [
        entry(&sections[0], 4, 5),
        entry(&sections[1], 3, 4),
        entry(&sections[2], 2, 5),
        entry(&sections[3], 1, 5),
    ];
    let current = units("Alpha");
    let target = units("Beta");
    let mut output = [0i32; 4];

    // SAFETY: the entries and their sections outlive the call, and the output
    // holds one slot per entry.
    let selected = unsafe {
        spanky_ui_page_cache_evictions(
            entries.as_ptr(),
            entries.len() as i32,
            current.as_ptr(),
            current.len() as i32,
            target.as_ptr(),
            target.len() as i32,
            2,
            2,
            output.as_mut_ptr(),
            output.len() as u32,
        )
    };
    assert_eq!(selected, 2);
    // Oldest first: Delta was touched last, then Gamma.
    assert_eq!(&output[..2], &[3, 2]);
}

#[test]
fn page_cache_evictions_refuse_unusable_input() {
    let sections = [units("Alpha"), units("Beta")];
    let entries = [entry(&sections[0], 2, 5), entry(&sections[1], 1, 4)];
    let mut output = [0i32; 2];

    // SAFETY: every pointer either is null or covers the announced storage.
    unsafe {
        // A null entry array.
        assert_eq!(
            spanky_ui_page_cache_evictions(
                std::ptr::null(),
                2,
                std::ptr::null(),
                0,
                std::ptr::null(),
                0,
                0,
                1,
                output.as_mut_ptr(),
                2,
            ),
            -1
        );
        // A section length below -1 is not a length at all.
        let broken = [entry(&sections[0], 2, -2)];
        assert_eq!(
            spanky_ui_page_cache_evictions(
                broken.as_ptr(),
                1,
                std::ptr::null(),
                0,
                std::ptr::null(),
                0,
                0,
                1,
                output.as_mut_ptr(),
                2,
            ),
            -1
        );
        // A null section with a real length is refused before the closure runs,
        // which is what keeps that closure panic-free.
        let dangling = [PageCacheEntry {
            section: std::ptr::null(),
            updated: 1,
            section_len: 5,
        }];
        assert_eq!(
            spanky_ui_page_cache_evictions(
                dangling.as_ptr(),
                1,
                std::ptr::null(),
                0,
                std::ptr::null(),
                0,
                0,
                1,
                output.as_mut_ptr(),
                2,
            ),
            -1
        );
        // An output buffer smaller than the announced selection.
        assert_eq!(
            spanky_ui_page_cache_evictions(
                entries.as_ptr(),
                2,
                std::ptr::null(),
                0,
                std::ptr::null(),
                0,
                0,
                2,
                output.as_mut_ptr(),
                1,
            ),
            -1
        );
    }
}

#[test]
fn page_cache_evictions_break_timestamp_ties_by_index() {
    let sections = [
        units("Alpha"),
        units("Beta"),
        units("Gamma"),
        units("Delta"),
    ];
    let entries = [
        entry(&sections[0], 5, 5),
        entry(&sections[1], 5, 4),
        entry(&sections[2], 4, 5),
        entry(&sections[3], 4, 5),
    ];
    let current = units("Alpha");
    let target = units("Beta");
    let mut output = [0i32; 2];

    // SAFETY: the entries and their sections outlive the call.
    let selected = unsafe {
        spanky_ui_page_cache_evictions(
            entries.as_ptr(),
            4,
            current.as_ptr(),
            5,
            target.as_ptr(),
            4,
            0,
            2,
            output.as_mut_ptr(),
            2,
        )
    };
    assert_eq!(selected, 2);
    // Gamma and Delta share a tick; the lower index goes first.
    assert_eq!(output, [2, 3]);
}

#[test]
fn page_cache_evictions_pair_the_missing_name_flag_with_the_length() {
    let alpha = units("Alpha");
    let entries = [
        entry(&alpha, 4, 5),
        PageCacheEntry {
            section: std::ptr::null(),
            updated: 3,
            section_len: -1,
        },
    ];
    let mut output = [0i32; 2];

    // SAFETY: the first section outlives the call; an empty name is not read.
    let selected = unsafe {
        spanky_ui_page_cache_evictions(
            entries.as_ptr(),
            2,
            std::ptr::null(),
            -1,
            std::ptr::null(),
            -1,
            0,
            2,
            output.as_mut_ptr(),
            2,
        )
    };
    // The -1 entry is the current and the target section at once; only the
    // named one stays eligible.
    assert_eq!(selected, 1);
    assert_eq!(output[0], 0);
}
