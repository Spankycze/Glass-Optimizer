use super::named::{
    ProcessAggregates, add_aggregate, aggregate_request_names, aggregate_row, emit_aggregate_rows,
    emit_named_process_rows, named_ids_arguments_are_readable, named_ids_request, process_stem,
    spanky_get_named_process_aggregate_utf8, spanky_get_named_process_ids_utf8,
};
use super::system::{
    NextProcessEntry, name_range_is_inside, next_process_entry, visit_system_process_information,
};
use super::write::{
    EntryCounters, ThreadCounts, TopWorkingSetCollection, entry_is_usable, filetime_ticks,
    needs_process_handle, prepare_snapshot_history, thread_count_for, uses_system_rows,
    write_process_snapshot,
};
use windows::Win32::System::WindowsProgramming::SYSTEM_PROCESS_INFORMATION;

#[test]
fn a_stem_drops_the_extension_and_keeps_a_name_that_is_only_an_extension() {
    assert_eq!(process_stem("chrome.exe"), "chrome");
    assert_eq!(process_stem("a.b.exe"), "a.b");
    assert_eq!(process_stem("cmd"), "cmd");
    assert_eq!(process_stem(".exe"), ".exe");
}

#[test]
fn a_null_buffer_is_a_size_query_only_without_capacity() {
    let names = b"chrome.exe";
    let readable = |buffer: *mut u8, capacity: usize, names: *const u8, length: usize| {
        named_ids_arguments_are_readable(buffer, capacity, names, length)
    };
    assert!(readable(
        std::ptr::null_mut(),
        0,
        names.as_ptr(),
        names.len()
    ));
    assert!(!readable(
        std::ptr::null_mut(),
        8,
        names.as_ptr(),
        names.len()
    ));
    assert!(!readable(
        std::ptr::null_mut(),
        0,
        std::ptr::null(),
        names.len()
    ));
    assert!(!readable(std::ptr::null_mut(), 0, names.as_ptr(), 0));
    assert!(!readable(
        std::ptr::null_mut(),
        0,
        names.as_ptr(),
        1024 * 1024 + 1
    ));
}

#[test]
fn a_request_lowers_its_names_and_refuses_an_empty_list() {
    let names = b"chrome.exe\n\nCCLeaner.exe\n";
    let wanted = unsafe { named_ids_request(std::ptr::null_mut(), 0, names.as_ptr(), names.len()) }
        .unwrap_or_default();
    assert_eq!(wanted.len(), 2);
    assert!(wanted.contains("chrome.exe"));
    assert!(wanted.contains("ccleaner.exe"));

    let blank = b"\n\n";
    assert!(
        unsafe { named_ids_request(std::ptr::null_mut(), 0, blank.as_ptr(), blank.len()) }
            .is_none()
    );
    let invalid = [0xffu8, 0xfe];
    assert!(
        unsafe { named_ids_request(std::ptr::null_mut(), 0, invalid.as_ptr(), invalid.len()) }
            .is_none()
    );
}

#[test]
fn rows_report_their_exact_negative_length_and_copy_without_a_terminator() {
    let rows = "chrome.exe\t42\n";
    assert_eq!(
        unsafe { emit_named_process_rows(rows, std::ptr::null_mut(), 0) },
        -(rows.len() as isize)
    );
    assert_eq!(
        unsafe { emit_named_process_rows(rows, std::ptr::null_mut(), 8) },
        -1
    );
    let mut small = [0u8; 4];
    assert_eq!(
        unsafe { emit_named_process_rows(rows, small.as_mut_ptr(), small.len()) },
        -(rows.len() as isize)
    );
    let mut buffer = [0xffu8; 32];
    let written = unsafe { emit_named_process_rows(rows, buffer.as_mut_ptr(), buffer.len()) };
    assert_eq!(written, rows.len() as isize);
    assert_eq!(&buffer[..rows.len()], rows.as_bytes());
    assert_eq!(buffer[rows.len()], 0xff);
}

#[test]
fn a_name_no_process_carries_answers_the_empty_row() {
    let names = b"spanky-not-a-process-xyz.exe";
    let mut buffer = [0u8; 4];
    let written = unsafe {
        spanky_get_named_process_ids_utf8(
            buffer.as_mut_ptr(),
            buffer.len(),
            names.as_ptr(),
            names.len(),
        )
    };
    assert_eq!(written, 1);
    assert_eq!(buffer[0], b'\n');
}
#[test]
fn an_aggregate_row_needs_a_name_and_two_numbers() {
    assert_eq!(
        aggregate_row("chrome.exe\t42\t1048576\t700"),
        Some(("chrome.exe", 1_048_576, 700))
    );
    assert_eq!(
        aggregate_row("chrome.exe\t42\t1048576\t700\textra"),
        Some(("chrome.exe", 1_048_576, 700))
    );
    assert_eq!(aggregate_row("chrome.exe\t42\t1048576"), None);
    assert_eq!(aggregate_row("chrome.exe"), None);
    assert_eq!(aggregate_row("chrome.exe\t42\teight\t700"), None);
    assert_eq!(aggregate_row("chrome.exe\t42\t8\tseven"), None);
}

#[test]
fn folding_a_match_adds_the_counters_and_saturates() {
    let mut aggregates = ProcessAggregates::new();
    add_aggregate(&mut aggregates, "chrome.exe".to_string(), 1_000, 20);
    add_aggregate(&mut aggregates, "chrome.exe".to_string(), 500, 5);
    assert_eq!(aggregates.get("chrome.exe"), Some(&(2, 1_500, 25)));

    let mut full = ProcessAggregates::new();
    full.insert("edge.exe".to_string(), (u64::MAX, u64::MAX, u64::MAX));
    add_aggregate(&mut full, "edge.exe".to_string(), 10, 10);
    assert_eq!(full.get("edge.exe"), Some(&(u64::MAX, u64::MAX, u64::MAX)));
}

#[test]
fn an_aggregate_request_trims_drops_control_names_and_lowers_the_rest() {
    let names = b" Chrome.EXE \r\nbad\ttab\n\nEDGE.exe";
    let wanted =
        unsafe { aggregate_request_names(names.as_ptr(), names.len()) }.unwrap_or_default();
    assert_eq!(wanted.len(), 2);
    assert!(wanted.contains("chrome.exe"));
    assert!(wanted.contains("edge.exe"));

    let blank = b"\n \n";
    let empty = unsafe { aggregate_request_names(blank.as_ptr(), blank.len()) }.unwrap_or_default();
    assert!(empty.is_empty());
    assert!(unsafe { aggregate_request_names(std::ptr::null(), 4) }.is_none());
    assert!(unsafe { aggregate_request_names(names.as_ptr(), 0) }.is_none());
    assert!(unsafe { aggregate_request_names(names.as_ptr(), 1024 * 1024 + 1) }.is_none());
}

#[test]
fn aggregate_rows_answer_the_negative_length_for_every_short_buffer() {
    let rows = "chrome.exe\t2\t2048\t40\n";
    assert_eq!(
        unsafe { emit_aggregate_rows(rows, std::ptr::null_mut(), 0) },
        -(rows.len() as isize)
    );
    assert_eq!(
        unsafe { emit_aggregate_rows(rows, std::ptr::null_mut(), 64) },
        -(rows.len() as isize)
    );
    let mut small = [0u8; 4];
    assert_eq!(
        unsafe { emit_aggregate_rows(rows, small.as_mut_ptr(), small.len()) },
        -(rows.len() as isize)
    );
    let mut buffer = [0xffu8; 32];
    let written = unsafe { emit_aggregate_rows(rows, buffer.as_mut_ptr(), buffer.len()) };
    assert_eq!(written, rows.len() as isize);
    assert_eq!(&buffer[..rows.len()], rows.as_bytes());
    assert_eq!(buffer[rows.len()], 0xff);
}

#[test]
fn an_aggregate_for_a_name_no_process_carries_is_empty() {
    let names = b"spanky-not-a-process-xyz.exe";
    let mut buffer = [0u8; 16];
    assert_eq!(
        unsafe {
            spanky_get_named_process_aggregate_utf8(
                std::ptr::null_mut(),
                0,
                names.as_ptr(),
                names.len(),
                0,
            )
        },
        0
    );
    assert_eq!(
        unsafe {
            spanky_get_named_process_aggregate_utf8(
                buffer.as_mut_ptr(),
                buffer.len(),
                names.as_ptr(),
                names.len(),
                0,
            )
        },
        0
    );
}
#[test]
fn an_entry_offset_ends_the_list_or_names_a_checked_step() {
    let entry_with = |offset: u32| SYSTEM_PROCESS_INFORMATION {
        NextEntryOffset: offset,
        ..Default::default()
    };

    assert!(matches!(
        next_process_entry(&entry_with(0), 4096),
        Some(NextProcessEntry::End)
    ));
    assert!(matches!(
        next_process_entry(&entry_with(4096), 8192),
        Some(NextProcessEntry::At(4096))
    ));
    assert!(next_process_entry(&entry_with(4096), 2048).is_none());
    assert!(next_process_entry(&entry_with(4), 4096).is_none());
    assert!(next_process_entry(&entry_with(130), 4096).is_none());
}

#[test]
fn a_name_range_must_sit_inside_the_filled_region() {
    let units = [b'a' as u16; 8];
    let base = units.as_ptr().cast::<u8>();
    let length = std::mem::size_of_val(&units);
    assert_eq!(
        name_range_is_inside(units.as_ptr(), 8, base, length),
        Some(true)
    );
    assert_eq!(
        name_range_is_inside(units.as_ptr(), 18, base, length),
        Some(false)
    );
    let inside = units.as_ptr().cast::<u8>().wrapping_add(2).cast::<u16>();
    assert_eq!(name_range_is_inside(inside, 2, base, length), Some(true));
    let unaligned = units.as_ptr().cast::<u8>().wrapping_add(1).cast::<u16>();
    assert_eq!(
        name_range_is_inside(unaligned, 2, base, length),
        Some(false)
    );
    assert_eq!(
        name_range_is_inside(units.as_ptr(), u16::MAX, base, length),
        Some(false)
    );
}

#[test]
fn the_live_process_table_walks_to_its_end() {
    let mut seen = 0u32;
    let finished = visit_system_process_information(|_| {
        seen += 1;
    });
    assert_eq!(finished, Some(()));
    assert!(seen > 0);
}
#[test]
fn only_the_system_row_modes_answer_from_one_pass() {
    for mode in [3, 6, 7, 8] {
        assert!(uses_system_rows(mode), "mode {mode}");
    }
    for mode in [0, 1, 2, 4, 5] {
        assert!(!uses_system_rows(mode), "mode {mode}");
    }
}

#[test]
fn a_history_pass_starts_only_when_its_handle_is_present() {
    assert!(prepare_snapshot_history(0, &mut None, None));
    assert!(!prepare_snapshot_history(7, &mut None, None));
    assert!(!prepare_snapshot_history(8, &mut None, None));
}

#[test]
fn a_row_is_usable_only_with_the_reads_its_mode_needs() {
    let none = EntryCounters::default();
    assert!(!entry_is_usable(2, &none));
    assert!(!entry_is_usable(4, &none));
    assert!(!entry_is_usable(5, &none));
    assert!(entry_is_usable(0, &none));
    assert!(entry_is_usable(3, &none));

    let memory = EntryCounters {
        memory_read: true,
        ..Default::default()
    };
    assert!(entry_is_usable(2, &memory));
    assert!(entry_is_usable(4, &memory));
    assert!(!entry_is_usable(5, &memory));

    let full = EntryCounters {
        memory_read: true,
        private_read: true,
        cpu_read: true,
        ..Default::default()
    };
    assert!(entry_is_usable(5, &full));
}

#[test]
fn a_process_handle_is_skipped_only_for_the_activity_modes_with_a_working_set() {
    assert!(!needs_process_handle(2, true));
    assert!(!needs_process_handle(4, true));
    assert!(needs_process_handle(2, false));
    assert!(needs_process_handle(4, false));
    assert!(needs_process_handle(3, true));
    assert!(needs_process_handle(0, false));
}

#[test]
fn thread_counts_answer_zero_when_the_mode_or_the_entry_has_none() {
    let mut counts = std::collections::HashMap::new();
    counts.insert(42u32, 7u32);
    let threads = ThreadCounts::Counts(counts);
    assert_eq!(thread_count_for(&threads, 3, 42), 7);
    assert_eq!(thread_count_for(&threads, 8, 42), 7);
    assert_eq!(thread_count_for(&threads, 3, 43), 0);
    assert_eq!(thread_count_for(&threads, 6, 42), 0);
    assert_eq!(thread_count_for(&ThreadCounts::NotRequested, 3, 42), 0);
    assert_eq!(thread_count_for(&ThreadCounts::Failed, 8, 42), 0);
}

#[test]
fn filetime_ticks_joins_the_high_and_low_words() {
    let time = windows::Win32::Foundation::FILETIME {
        dwLowDateTime: 0x1111_1111,
        dwHighDateTime: 0x2222_2222,
    };
    assert_eq!(filetime_ticks(time), 0x2222_2222_1111_1111);
}

#[test]
fn the_top_working_set_collection_keeps_the_leaders_in_order() {
    let mut top = TopWorkingSetCollection::new(true);
    let mut working_sets: Vec<u64> = (1..=40u64).map(|value| value * 100).collect();
    working_sets.reverse();
    for (index, working_set) in working_sets.into_iter().enumerate() {
        top.keep(index as u32 + 1, &[b'a' as u16; 3], working_set);
    }
    let mut output = String::new();
    top.append_rows(&mut output);
    let rows: Vec<&str> = output.lines().collect();
    assert_eq!(rows.len(), super::row::TOP_WORKING_SET_COUNT);
    let mut previous = u64::MAX;
    for row in rows {
        let working_set: u64 = row
            .split('\t')
            .nth(2)
            .and_then(|value| value.parse().ok())
            .unwrap_or(0);
        assert!(
            working_set <= previous,
            "{row} must not outrank the row before"
        );
        assert_eq!(working_set % 100, 0);
        assert!(row.ends_with("\t0"));
        previous = working_set;
    }
}

#[test]
fn a_snapshot_request_needs_its_buffer_and_its_history() {
    assert_eq!(
        unsafe { write_process_snapshot(std::ptr::null_mut(), 8, 0, None, None, None) },
        -1
    );
    assert_eq!(
        unsafe { write_process_snapshot(std::ptr::null_mut(), 0, 7, None, None, None) },
        -1
    );

    let required = unsafe { write_process_snapshot(std::ptr::null_mut(), 0, 0, None, None, None) };
    assert!(required < 0, "a size query answers the required length");
    let mut buffer = vec![0u8; (-required) as usize + 64 * 1024];
    assert!(
        unsafe { write_process_snapshot(buffer.as_mut_ptr(), buffer.len(), 0, None, None, None,) }
            > 0
    );
}
