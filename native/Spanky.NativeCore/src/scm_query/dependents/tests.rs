use super::*;
use windows::core::PWSTR;
use windows::Win32::System::Services::{ENUM_SERVICE_STATUSW, SERVICE_RUNNING};

fn name_units(name: &str) -> Vec<u16> {
    name.encode_utf16().chain(std::iter::once(0)).collect()
}

/// A buffer shaped like the one `EnumDependentServicesW` fills: the records
/// first, then the names they point at.
fn row_buffer(rows: &[(&str, u32)]) -> Vec<u8> {
    let item_size = std::mem::size_of::<ENUM_SERVICE_STATUSW>();
    let names: Vec<Vec<u16>> = rows.iter().map(|(name, _)| name_units(name)).collect();
    let names_bytes: usize = names.iter().map(|units| units.len() * 2).sum();
    let mut bytes = vec![0u8; item_size * rows.len() + names_bytes];

    let mut name_offset = item_size * rows.len();
    for (index, ((_, state), units)) in rows.iter().zip(names.iter()).enumerate() {
        let mut item: ENUM_SERVICE_STATUSW = unsafe { std::mem::zeroed() };
        let name_ptr = unsafe { bytes.as_mut_ptr().add(name_offset) } as usize;
        item.lpServiceName = PWSTR(name_ptr as *mut u16);
        item.ServiceStatus.dwCurrentState = if *state == 0 {
            SERVICE_RUNNING
        } else {
            windows::Win32::System::Services::SERVICE_STATUS_CURRENT_STATE(*state)
        };
        unsafe {
            std::ptr::write_unaligned(
                bytes
                    .as_mut_ptr()
                    .add(index * item_size)
                    .cast::<ENUM_SERVICE_STATUSW>(),
                item,
            );
            std::ptr::copy_nonoverlapping(
                units.as_ptr().cast::<u8>(),
                bytes.as_mut_ptr().add(name_offset),
                units.len() * 2,
            );
        }
        name_offset += units.len() * 2;
    }
    bytes
}

fn usable(name: &str) -> bool {
    let units = name_units(name);
    unsafe { service_name_is_usable(units.as_ptr()) }
}

#[test]
fn a_service_name_must_be_short_utf16_without_control_characters() {
    assert!(usable("EventLog"));
    assert!(usable("a"));
    // No name at all, or one past the 256-unit limit, is refused; the limit
    // itself is inclusive.
    assert!(!usable(""));
    assert!(usable(&"a".repeat(MAX_NAME_UNITS)));
    assert!(!usable(&"a".repeat(MAX_NAME_UNITS + 1)));
    // Characters the TSV row could not survive are refused up front.
    assert!(!usable("bad\tname"));
    assert!(!usable("bad\rname"));
    assert!(!usable("bad\nname"));
}

#[test]
fn a_name_that_is_not_utf16_is_refused() {
    // A lone high surrogate is not a valid UTF-16 string.
    let units = [0xD800u16, 0];
    assert!(!unsafe { service_name_is_usable(units.as_ptr()) });
}

#[test]
fn the_snapshot_writer_answers_size_capacity_and_written_bytes() {
    let text = "Dnscache\t4\n";
    let required = text.len() + 1;

    // The size query reports the capacity including the terminator.
    assert_eq!(
        unsafe { write_snapshot(text, std::ptr::null_mut(), 0) },
        required as isize
    );

    // A null buffer with a real capacity is not a size query.
    assert_eq!(
        unsafe { write_snapshot(text, std::ptr::null_mut(), 64) },
        ABI_ERROR
    );

    // One byte short reports the exact capacity, negated.
    let mut small = vec![0u8; required - 1];
    assert_eq!(
        unsafe { write_snapshot(text, small.as_mut_ptr(), small.len()) },
        -(required as isize)
    );

    // An exact buffer is written with its terminator and reports the text length.
    let mut exact = vec![0u8; required];
    assert_eq!(
        unsafe { write_snapshot(text, exact.as_mut_ptr(), exact.len()) },
        text.len() as isize
    );
    assert_eq!(&exact[..text.len()], text.as_bytes());
    assert_eq!(exact[text.len()], 0);
}

#[test]
fn an_empty_snapshot_still_needs_one_byte() {
    assert_eq!(unsafe { write_snapshot("", std::ptr::null_mut(), 0) }, 1);
}

#[test]
fn rows_are_formatted_in_enumeration_order() {
    let bytes = row_buffer(&[("Dnscache", 0), ("LanmanWorkstation", 0)]);
    let output = dependent_rows(&bytes, 2, bytes.len() as u32).unwrap();
    assert_eq!(output, "Dnscache\t4\nLanmanWorkstation\t4\n");
}

#[test]
fn a_repeated_row_refuses_the_whole_snapshot() {
    let bytes = row_buffer(&[("Dnscache", 0), ("dnscache", 0)]);
    assert_eq!(dependent_rows(&bytes, 2, bytes.len() as u32), None);
}

#[test]
fn a_row_count_past_the_buffer_is_refused() {
    let bytes = row_buffer(&[("Dnscache", 0)]);
    // Two records announced, one present.
    assert_eq!(dependent_rows(&bytes, 2, bytes.len() as u32), None);
    // A reported length past the buffer is refused too.
    assert_eq!(dependent_rows(&bytes, 1, bytes.len() as u32 + 1), None);
    assert!(dependent_rows(&bytes, 1, 0).is_some());
}

#[test]
fn a_row_with_an_unusable_state_or_name_is_refused() {
    // State 0 and 8 are outside the ServiceController range.
    let bytes = row_buffer(&[("Dnscache", 0)]);
    let item_size = std::mem::size_of::<ENUM_SERVICE_STATUSW>();
    let mut item: ENUM_SERVICE_STATUSW =
        unsafe { std::ptr::read_unaligned(bytes.as_ptr().cast::<ENUM_SERVICE_STATUSW>()) };
    item.ServiceStatus.dwCurrentState =
        windows::Win32::System::Services::SERVICE_STATUS_CURRENT_STATE(8);
    let mut bad_state = bytes.clone();
    unsafe {
        std::ptr::write_unaligned(bad_state.as_mut_ptr().cast::<ENUM_SERVICE_STATUSW>(), item)
    };
    assert_eq!(dependent_rows(&bad_state, 1, bad_state.len() as u32), None);
    assert_eq!(item_size, std::mem::size_of::<ENUM_SERVICE_STATUSW>());

    // A tab inside the name would split the row.
    let tabbed = row_buffer(&[("bad\tname", 0)]);
    assert_eq!(dependent_rows(&tabbed, 1, tabbed.len() as u32), None);
}

#[test]
fn a_name_pointer_outside_the_buffer_is_refused() {
    let bytes = row_buffer(&[("Dnscache", 0)]);
    let mut item: ENUM_SERVICE_STATUSW =
        unsafe { std::ptr::read_unaligned(bytes.as_ptr().cast::<ENUM_SERVICE_STATUSW>()) };

    // Before the buffer, and at its very end.
    let base = bytes.as_ptr() as usize;
    for pointer in [base - 2, base + bytes.len()] {
        item.lpServiceName = PWSTR(pointer as *mut u16);
        let mut outside = bytes.clone();
        unsafe {
            std::ptr::write_unaligned(outside.as_mut_ptr().cast::<ENUM_SERVICE_STATUSW>(), item)
        };
        assert_eq!(dependent_rows(&outside, 1, outside.len() as u32), None);
    }

    // A name that starts on an odd byte cannot be UTF-16.
    item.lpServiceName = PWSTR((base + 1) as *mut u16);
    let mut odd = bytes.clone();
    unsafe { std::ptr::write_unaligned(odd.as_mut_ptr().cast::<ENUM_SERVICE_STATUSW>(), item) };
    assert_eq!(dependent_rows(&odd, 1, odd.len() as u32), None);
}
