use super::part1::*;
use super::part2::*;

use super::*;

#[test]
fn utf16_contains_ascii_matches_case_insensitively_and_rejects_non_ascii() {
    let gpu_3d: Vec<u16> = "pid_1234_luid_0x0000_engtype_3D".encode_utf16().collect();
    assert!(utf16_contains_ascii(&gpu_3d, b"engtype_3d"));
    assert!(!utf16_contains_ascii(&gpu_3d, b"engtype_compute"));

    let non_ascii: Vec<u16> = "ěngtype_3d".encode_utf16().collect();
    assert!(!utf16_contains_ascii(&non_ascii, b"engtype_3d"));
}

#[test]
fn is_valid_logical_cpu_name_validates_single_and_group_formats() {
    let encode = |s: &str| -> Vec<u16> { s.encode_utf16().collect() };
    assert!(is_valid_logical_cpu_name(&encode("0,15")));
    assert!(is_valid_logical_cpu_name(&encode("7")));
    assert!(!is_valid_logical_cpu_name(&encode("_Total")));
    assert!(!is_valid_logical_cpu_name(&encode("0,_Total")));
    assert!(!is_valid_logical_cpu_name(&encode("")));
}

#[test]
fn only_a_valid_percentage_counts_as_a_sample() {
    assert_eq!(percent_value(0, 42.5), Some(42.5));
    assert_eq!(percent_value(1, 0.0), Some(0.0));
    assert_eq!(percent_value(1, 100.0), Some(100.0));
    // CStatus above one is PDH's own "no data" mark.
    assert_eq!(percent_value(2, 42.5), None);
    assert_eq!(percent_value(1, f64::NAN), None);
    assert_eq!(percent_value(0, f64::INFINITY), None);
    assert_eq!(percent_value(0, -0.5), None);
    assert_eq!(percent_value(0, 100.5), None);
}

#[test]
fn a_name_window_stays_inside_the_filled_buffer() {
    // The name starts four units into a buffer that ends 40 bytes later, so
    // eighteen units fit; the cap only bites on a longer remaining span.
    assert_eq!(name_window(1_000, 1_008, 1_040), Some(16));
    assert_eq!(name_window(0, 0, 4), Some(2));
    assert_eq!(
        name_window(0, 0, 2 * NAME_UNITS_LIMIT + 2),
        Some(NAME_UNITS_LIMIT)
    );
    // An odd tail cannot hold a whole unit.
    assert_eq!(name_window(0, 0, 1), Some(0));
    // A name at or past the end, or before the buffer, has no window.
    assert_eq!(name_window(1_000, 1_040, 1_040), None);
    assert_eq!(name_window(1_000, 1_041, 1_040), None);
    assert_eq!(name_window(1_000, 999, 1_040), None);
}

#[test]
fn nul_terminated_stops_at_the_terminator() {
    let with_nul = [u16::from(b'a'), u16::from(b'b'), 0, u16::from(b'c')];
    assert_eq!(
        nul_terminated(&with_nul),
        Some(&[u16::from(b'a'), u16::from(b'b')][..])
    );
    assert_eq!(nul_terminated(&[0u16, 1]), Some(&[][..]));
    // Without a terminator there is no name to read.
    assert_eq!(nul_terminated(&[1u16, 2]), None);
}

#[test]
fn a_row_name_is_read_from_the_buffer_it_points_into() {
    let mut names: Vec<u16> = "pid_7_engtype_3D\0".encode_utf16().collect();
    let start = names.as_ptr() as usize;
    let end = start + names.len() * 2;
    let mut item: PDH_FMT_COUNTERVALUE_ITEM_W = unsafe { std::mem::zeroed() };
    item.szName.0 = names.as_mut_ptr();

    let units = unsafe { row_units(&item, start, end) };
    assert_eq!(units, Some(&names[..names.len() - 1]));

    // A window that starts past the name has nothing to read.
    assert_eq!(unsafe { row_units(&item, start + 2, end) }, None);
    // A name at the buffer end, or a null one, is refused.
    assert_eq!(unsafe { row_units(&item, end, end) }, None);
    item.szName.0 = std::ptr::null_mut();
    assert_eq!(unsafe { row_units(&item, start, end) }, None);
    // Without a terminator inside the window there is no name.
    item.szName.0 = names.as_mut_ptr();
    assert_eq!(unsafe { row_units(&item, start, start + 4) }, None);
}

#[test]
fn only_3d_and_compute_engines_count() {
    let encode = |text: &str| -> Vec<u16> { text.encode_utf16().collect() };
    assert!(is_gpu_engine(&encode(
        "pid_1_luid_0x0_0x0_phys_0_eng_0_engtype_3D"
    )));
    assert!(is_gpu_engine(&encode("pid_2_luid_0x0_0x0_engtype_Compute")));
    assert!(!is_gpu_engine(&encode("pid_3_luid_0x0_0x0_engtype_Copy")));
    assert!(!is_gpu_engine(&encode("")));
    // A non-ASCII unit cannot satisfy an ASCII needle.
    assert!(!is_gpu_engine(&encode("engtype_3\u{10e}")));
}

#[test]
fn a_gpu_row_needs_a_valid_percentage_and_an_engine_name() {
    let mut names: Vec<u16> = "pid_9_engtype_3D\0".encode_utf16().collect();
    let start = names.as_ptr() as usize;
    let end = start + names.len() * 2;
    let mut item: PDH_FMT_COUNTERVALUE_ITEM_W = unsafe { std::mem::zeroed() };
    item.szName.0 = names.as_mut_ptr();
    item.FmtValue.Anonymous.doubleValue = 37.5;
    assert_eq!(unsafe { item_gpu_usage(&item, start, end) }, Some(37.5));

    // PDH's own "no data" mark turns the row into nothing.
    item.FmtValue.CStatus = 2;
    assert_eq!(unsafe { item_gpu_usage(&item, start, end) }, None);

    // A copy engine is not reported even with a valid percentage.
    let mut copy: Vec<u16> = "pid_9_engtype_Copy\0".encode_utf16().collect();
    let copy_start = copy.as_ptr() as usize;
    let copy_end = copy_start + copy.len() * 2;
    let mut copy_item: PDH_FMT_COUNTERVALUE_ITEM_W = unsafe { std::mem::zeroed() };
    copy_item.szName.0 = copy.as_mut_ptr();
    copy_item.FmtValue.Anonymous.doubleValue = 10.0;
    assert_eq!(
        unsafe { item_gpu_usage(&copy_item, copy_start, copy_end) },
        None
    );
}
