use super::accumulator::{
    spanky_ai_accumulator_add, spanky_ai_accumulator_create, spanky_ai_accumulator_destroy,
    spanky_ai_accumulator_reset, spanky_ai_accumulator_text, spanky_ai_accumulator_total,
    CandidateAccumulator,
};
use super::cache::{spanky_ui_page_cache_capacity, spanky_ui_page_cache_evictions, PageCacheEntry};
use super::foreground::{
    ForegroundResponseProbeInput, ForegroundResponseSnapshot, ForegroundResponseWindow,
};
use super::query::spanky_ai_candidate_query;
use super::{MAX_NAME, MAX_TEXT};

fn units(value: &str) -> Vec<u16> {
    value.encode_utf16().collect()
}

fn entry(section: &[u16], updated: i64) -> PageCacheEntry {
    PageCacheEntry {
        section: section.as_ptr(),
        updated,
        section_len: section.len() as i32,
    }
}

fn evict(
    entries: &[PageCacheEntry],
    current: &[u16],
    target: &[u16],
    max_pages: i32,
    max_evictions: i32,
    output: &mut [i32],
) -> i32 {
    unsafe {
        spanky_ui_page_cache_evictions(
            entries.as_ptr(),
            entries.len() as i32,
            current.as_ptr(),
            current.len() as i32,
            target.as_ptr(),
            target.len() as i32,
            max_pages,
            max_evictions,
            output.as_mut_ptr(),
            output.len() as u32,
        )
    }
}

fn query(op: u32, first: &[u16], second: &[u16]) -> i32 {
    unsafe {
        spanky_ai_candidate_query(
            op,
            first.as_ptr(),
            first.len() as u32,
            second.as_ptr(),
            second.len() as u32,
        )
    }
}

struct Accumulator(*mut CandidateAccumulator);

impl Accumulator {
    fn new() -> Self {
        let handle = spanky_ai_accumulator_create();
        assert!(!handle.is_null(), "accumulator allocation");
        Self(handle)
    }

    fn add(&self, id: i32, name: &str, cpu: f64, observed: u8) -> i32 {
        let name = units(name);
        unsafe {
            spanky_ai_accumulator_add(self.0, id, name.as_ptr(), name.len() as u32, cpu, observed)
        }
    }

    fn text(&self) -> Option<String> {
        let mut length = 0u32;
        if unsafe { spanky_ai_accumulator_text(self.0, std::ptr::null_mut(), 0, &mut length) } != 1
        {
            return None;
        }
        let mut buffer = vec![0u16; length as usize];
        if unsafe { spanky_ai_accumulator_text(self.0, buffer.as_mut_ptr(), length, &mut length) }
            != 1
        {
            return None;
        }
        String::from_utf16(&buffer).ok()
    }

    fn total(&self) -> Option<f64> {
        let mut total = 0.0;
        if unsafe { spanky_ai_accumulator_total(self.0, &mut total) } != 1 {
            return None;
        }
        Some(total)
    }
}

impl Drop for Accumulator {
    fn drop(&mut self) {
        unsafe { spanky_ai_accumulator_destroy(self.0) };
    }
}

#[test]
fn page_cache_capacity_is_the_overflow_above_the_page_budget() {
    assert_eq!(spanky_ui_page_cache_capacity(12, 10, 5), 2);
    assert_eq!(spanky_ui_page_cache_capacity(30, 10, 5), 5);
    assert_eq!(spanky_ui_page_cache_capacity(10, 10, 5), 0);
    assert_eq!(spanky_ui_page_cache_capacity(9, 10, 5), 0);
    assert_eq!(spanky_ui_page_cache_capacity(12, 10, 0), 0);
    assert_eq!(spanky_ui_page_cache_capacity(12, 10, -1), 0);
}

#[test]
fn page_cache_evictions_take_the_oldest_unpinned_entries_first() {
    let cached = units("Cached");
    let current = units("Current");
    let target = units("Target");
    let other = units("Other");
    let entries = [
        entry(&cached, 30),
        entry(&current, 10),
        entry(&target, 20),
        entry(&other, 40),
    ];
    let mut output = [-1; 2];
    assert_eq!(evict(&entries, &current, &target, 2, 2, &mut output), 2);
    assert_eq!(output, [0, 3]);
}

#[test]
fn page_cache_evictions_break_equal_timestamps_by_entry_order() {
    let first = units("First");
    let second = units("Second");
    let oldest = units("Oldest");
    let current = units("Current");
    let target = units("Target");
    let entries = [entry(&first, 10), entry(&second, 10), entry(&oldest, 5)];
    let mut output = [-1; 2];
    assert_eq!(evict(&entries, &current, &target, 0, 2, &mut output), 2);
    assert_eq!(output, [2, 0]);
}

#[test]
fn page_cache_evictions_compare_pinned_names_ordinal_ignoring_case() {
    let cached = units("CACHED");
    let other = units("Other");
    let current = units("Current");
    let target = units("cached");
    let entries = [entry(&cached, 5), entry(&current, 6), entry(&other, 7)];
    let mut output = [-1; 3];
    assert_eq!(evict(&entries, &current, &target, 0, 3, &mut output), 1);
    assert_eq!(output[0], 2);
}

#[test]
fn an_absent_section_is_evicted_and_matches_only_an_absent_current_section() {
    let cached = units("Cached");
    let current = units("Current");
    let target = units("Target");
    let entries = [
        PageCacheEntry {
            section: std::ptr::null(),
            updated: 5,
            section_len: -1,
        },
        entry(&cached, 9),
    ];
    let mut output = [-1; 2];
    assert_eq!(evict(&entries, &current, &target, 0, 2, &mut output), 2);
    assert_eq!(output, [0, 1]);

    let selected = unsafe {
        spanky_ui_page_cache_evictions(
            entries.as_ptr(),
            2,
            std::ptr::null(),
            -1,
            target.as_ptr(),
            target.len() as i32,
            0,
            2,
            output.as_mut_ptr(),
            2,
        )
    };
    assert_eq!(selected, 1);
    assert_eq!(output[0], 1);
}

#[test]
fn page_cache_evictions_reject_a_count_outside_the_process_limit() {
    let cached = units("Cached");
    let current = units("Current");
    let target = units("Target");
    let mut output = [-1; 2];

    let oversized: Vec<PageCacheEntry> = (0..=super::MAX_PROCESSES)
        .map(|updated| entry(&cached, updated as i64))
        .collect();
    assert_eq!(evict(&oversized, &current, &target, 0, 2, &mut output), -1);
}

#[test]
fn page_cache_evictions_do_nothing_when_the_budget_is_not_exceeded() {
    let cached = units("Cached");
    let current = units("Current");
    let target = units("Target");
    let entries = [entry(&cached, 5)];
    let mut output = [-1; 1];
    assert_eq!(evict(&entries, &current, &target, 4, 4, &mut output), 0);
    assert_eq!(output, [-1]);
}

#[test]
fn page_cache_evictions_refuse_a_selective_buffer_that_cannot_hold_the_choice() {
    let first = units("First");
    let second = units("Second");
    let third = units("Third");
    let current = units("Current");
    let target = units("Target");
    let entries = [entry(&first, 1), entry(&second, 2), entry(&third, 3)];
    let mut output = [-1; 2];
    assert_eq!(evict(&entries, &current, &target, 0, 3, &mut output), -1);
}

#[test]
fn page_cache_evictions_reject_evidence_they_cannot_read() {
    let cached = units("Cached");
    let current = units("Current");
    let target = units("Target");
    let mut output = [-1; 2];

    let missing = [
        PageCacheEntry {
            section: std::ptr::null(),
            updated: 1,
            section_len: 4,
        },
        entry(&cached, 2),
    ];
    assert_eq!(evict(&missing, &current, &target, 0, 2, &mut output), -1);

    let impossible = [
        PageCacheEntry {
            section: cached.as_ptr(),
            updated: 1,
            section_len: -2,
        },
        entry(&cached, 2),
    ];
    assert_eq!(evict(&impossible, &current, &target, 0, 2, &mut output), -1);

    let readable = [entry(&cached, 1), entry(&cached, 2)];
    let unaligned = (current.as_ptr() as *const u8).wrapping_add(1) as *const u16;
    assert_eq!(
        unsafe {
            spanky_ui_page_cache_evictions(
                readable.as_ptr(),
                2,
                unaligned,
                1,
                target.as_ptr(),
                target.len() as i32,
                0,
                2,
                output.as_mut_ptr(),
                2,
            )
        },
        -1
    );
    assert_eq!(
        unsafe {
            spanky_ui_page_cache_evictions(
                std::ptr::null(),
                2,
                current.as_ptr(),
                current.len() as i32,
                target.as_ptr(),
                target.len() as i32,
                0,
                2,
                output.as_mut_ptr(),
                2,
            )
        },
        -1
    );
    assert_eq!(
        unsafe {
            spanky_ui_page_cache_evictions(
                readable.as_ptr(),
                2,
                current.as_ptr(),
                -2,
                target.as_ptr(),
                target.len() as i32,
                0,
                2,
                output.as_mut_ptr(),
                2,
            )
        },
        -1
    );
    assert_eq!(
        unsafe {
            spanky_ui_page_cache_evictions(
                readable.as_ptr(),
                2,
                current.as_ptr(),
                current.len() as i32,
                target.as_ptr(),
                target.len() as i32,
                0,
                2,
                std::ptr::null_mut(),
                2,
            )
        },
        -1
    );
}

#[test]
fn candidate_query_recognises_measured_ids_by_exact_group() {
    let none = units("");
    assert_eq!(query(0, &units("perf.synthetic"), &none), 1);
    assert_eq!(query(0, &units("sys.ait"), &none), 1);
    assert_eq!(query(0, &units("privacy.tips3"), &none), 1);
    assert_eq!(query(0, &units("UI.SearchFeed"), &none), 0);
    assert_eq!(query(0, &units("ui.unknown"), &none), 0);
    assert_eq!(query(0, &units(&"a".repeat(257)), &none), -1);
}

#[test]
fn candidate_query_defers_by_group_and_observed_component() {
    let none = units("");
    assert_eq!(query(1, &units("sys.gamedvr"), &none), 1);
    assert_eq!(query(1, &units("sys.capture"), &none), 1);
    assert_eq!(query(1, &units("sys.unknown"), &none), 2);
    assert_eq!(query(1, &units("perf.synthetic"), &none), 0);
    assert_eq!(
        query(1, &units("sys.inventory"), &units("CompatTelRunner.exe")),
        0
    );
    assert_eq!(query(1, &units("sys.inventory"), &units("svchost.exe")), 3);
    assert_eq!(query(1, &units("ui.thumbcache"), &units("explorer.exe")), 0);
    assert_eq!(query(1, &units("ui.thumbcache"), &none), 4);
    assert_eq!(
        query(1, &units("ui.searchhistory"), &units("SearchHost.exe")),
        0
    );
    assert_eq!(query(1, &units("ui.searchhistory"), &none), 5);
    assert_eq!(
        query(
            1,
            &units("ui.startrecommend"),
            &units("ShellExperienceHost.exe")
        ),
        0
    );
    assert_eq!(query(1, &units("ui.startrecommend"), &none), 6);
}

#[test]
fn candidate_query_recognises_observed_shell_processes() {
    let none = units("");
    for name in [
        "explorer",
        "SearchHost",
        "SearchApp",
        "StartMenuExperienceHost",
        "ShellExperienceHost",
        "Widgets",
        "WidgetService",
        "RuntimeBroker",
        "dwm",
    ] {
        assert_eq!(query(3, &units(name), &none), 1, "{name}");
    }
    assert_eq!(query(3, &units("EXPLORER"), &none), 1);
    assert_eq!(query(3, &units("CompatTelRunner.exe"), &none), 1);
    assert_eq!(query(3, &units("notepad"), &none), 0);
}

#[test]
fn candidate_query_rejects_the_retired_operation_and_overlong_text() {
    let none = units("");
    assert_eq!(query(2, &units("explorer"), &none), -1);
    assert_eq!(query(4, &units("explorer"), &none), -1);
    assert_eq!(query(3, &units(&"a".repeat(MAX_NAME + 1)), &none), -1);
    assert_eq!(
        query(
            1,
            &units("sys.inventory"),
            &units(&"a".repeat(MAX_TEXT + 1))
        ),
        -1
    );
}

#[test]
fn accumulator_text_is_ordinal_sorted_and_keeps_one_spelling_per_group() {
    let accumulator = Accumulator::new();
    assert_eq!(accumulator.add(1, "explorer", 3.5, 1), 1);
    assert_eq!(accumulator.add(2, "EXPLORER", 2.0, 1), 1);
    assert_eq!(accumulator.add(3, "dwm", 1.0, 1), 1);
    assert_eq!(accumulator.add(4, "SearchHost", 0.01, 1), 1);
    assert_eq!(accumulator.add(5, "notepad", 5.0, 0), 1);
    assert_eq!(accumulator.text().as_deref(), Some("dwm|explorer"));
    let total = accumulator.total().expect("total");
    assert!((total - 11.51).abs() < 1e-9, "total {total}");
}

#[test]
fn accumulator_text_reports_the_needed_length_before_copying() {
    let accumulator = Accumulator::new();
    assert_eq!(accumulator.add(1, "dwm", 1.0, 1), 1);
    assert_eq!(accumulator.add(2, "explorer", 1.0, 1), 1);
    let mut length = 0u32;
    assert_eq!(
        unsafe { spanky_ai_accumulator_text(accumulator.0, std::ptr::null_mut(), 0, &mut length) },
        1
    );
    assert_eq!(length, 12);

    let mut too_small = [0u16; 11];
    assert_eq!(
        unsafe {
            spanky_ai_accumulator_text(accumulator.0, too_small.as_mut_ptr(), 11, &mut length)
        },
        0
    );
    assert_eq!(length, 12);
    assert_eq!(
        unsafe { spanky_ai_accumulator_text(accumulator.0, std::ptr::null_mut(), 1, &mut length) },
        0
    );
    let mut oversized = vec![0u16; MAX_TEXT + 1];
    assert_eq!(
        unsafe {
            spanky_ai_accumulator_text(
                accumulator.0,
                oversized.as_mut_ptr(),
                MAX_TEXT as u32 + 1,
                &mut length,
            )
        },
        0
    );
    assert_eq!(
        unsafe {
            spanky_ai_accumulator_text(accumulator.0, std::ptr::null_mut(), 0, std::ptr::null_mut())
        },
        0
    );
}

#[test]
fn an_observed_flag_outside_zero_or_one_poisons_the_accumulator() {
    let accumulator = Accumulator::new();
    assert_eq!(accumulator.add(1, "explorer", 1.0, 2), 0);
    assert_eq!(accumulator.add(2, "dwm", 1.0, 1), 0);
    assert_eq!(accumulator.text(), None);
    let mut total = 0.0;
    assert_eq!(
        unsafe { spanky_ai_accumulator_total(accumulator.0, &mut total) },
        0
    );
    assert!(total.is_nan());
}

#[test]
fn an_unreadable_name_poisons_the_accumulator() {
    let accumulator = Accumulator::new();
    assert_eq!(
        unsafe { spanky_ai_accumulator_add(accumulator.0, 1, std::ptr::null(), 2, 1.0, 0) },
        0
    );
    assert_eq!(accumulator.add(2, "dwm", 1.0, 1), 0);
}

#[test]
fn accumulator_reset_clears_every_component_and_total() {
    let accumulator = Accumulator::new();
    assert_eq!(accumulator.add(1, "explorer", 1.0, 1), 1);
    assert_eq!(unsafe { spanky_ai_accumulator_reset(accumulator.0) }, 1);
    assert_eq!(accumulator.text().as_deref(), Some(""));
    assert_eq!(accumulator.total(), Some(0.0));
}

#[test]
fn a_null_handle_reports_unavailable_state() {
    let name = units("dwm");
    let mut total = 0.0;
    let mut length = 9;
    assert_eq!(
        unsafe { spanky_ai_accumulator_reset(std::ptr::null_mut()) },
        0
    );
    assert_eq!(
        unsafe {
            spanky_ai_accumulator_add(
                std::ptr::null_mut(),
                1,
                name.as_ptr(),
                name.len() as u32,
                1.0,
                0,
            )
        },
        0
    );
    assert_eq!(
        unsafe { spanky_ai_accumulator_total(std::ptr::null_mut(), &mut total) },
        0
    );
    assert!(total.is_nan());
    assert_eq!(
        unsafe {
            spanky_ai_accumulator_text(std::ptr::null_mut(), std::ptr::null_mut(), 0, &mut length)
        },
        0
    );
    assert_eq!(length, 0);
    unsafe { spanky_ai_accumulator_destroy(std::ptr::null_mut()) };
}

#[test]
fn ffi_struct_sizes_stay_pinned_to_the_managed_mirrors() {
    assert_eq!(std::mem::size_of::<PageCacheEntry>(), 24);
    assert_eq!(std::mem::size_of::<ForegroundResponseProbeInput>(), 32);
    assert_eq!(std::mem::size_of::<ForegroundResponseSnapshot>(), 32);
    assert_eq!(std::mem::size_of::<ForegroundResponseWindow>(), 48);
}
