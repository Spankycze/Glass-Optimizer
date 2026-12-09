use super::*;
use windows::core::PWSTR;
use windows::Win32::System::Services::SERVICE_STATUS_CURRENT_STATE;

/// A buffer shaped like the one `EnumServicesStatusExW` fills: the records
/// first, then the names they point at.
fn record_buffer(rows: &[(&str, u32)]) -> ServiceEnumeration {
    let item_size = std::mem::size_of::<ENUM_SERVICE_STATUS_PROCESSW>();
    let names: Vec<Vec<u16>> = rows
        .iter()
        .map(|(name, _)| name.encode_utf16().chain(std::iter::once(0)).collect())
        .collect();
    let names_bytes: usize = names.iter().map(|units| units.len() * 2).sum();
    let total = item_size * rows.len() + names_bytes;
    let mut storage = vec![0u64; total.div_ceil(8)];
    let base = storage.as_mut_ptr().cast::<u8>();
    let mut name_offset = item_size * rows.len();
    for (index, ((_, state), units)) in rows.iter().zip(names.iter()).enumerate() {
        let mut item: ENUM_SERVICE_STATUS_PROCESSW = unsafe { std::mem::zeroed() };
        item.lpServiceName = PWSTR(unsafe { base.add(name_offset) } as *mut u16);
        item.ServiceStatusProcess.dwCurrentState = SERVICE_STATUS_CURRENT_STATE(*state);
        unsafe {
            std::ptr::write_unaligned(
                base.add(index * item_size)
                    .cast::<ENUM_SERVICE_STATUS_PROCESSW>(),
                item,
            );
            std::ptr::copy_nonoverlapping(
                units.as_ptr().cast::<u8>(),
                base.add(name_offset),
                units.len() * 2,
            );
        }
        name_offset += units.len() * 2;
    }
    ServiceEnumeration {
        storage,
        used: total,
        returned: rows.len() as u32,
        actual: total as u32,
    }
}

fn row(name: &str, state: u32) -> ServiceRow {
    ServiceRow {
        name: name.to_string(),
        state,
    }
}

#[test]
fn rows_are_read_in_enumeration_order() {
    let enumeration = record_buffer(&[("EventLog", 4), ("Dnscache", 1)]);
    let rows = enumerated_rows(&enumeration).unwrap();
    assert_eq!(rows.len(), 2);
    assert_eq!(rows[0].name, "EventLog");
    assert_eq!(rows[0].state, 4);
    assert_eq!(rows[1].name, "Dnscache");
    assert_eq!(rows[1].state, 1);
}

#[test]
fn a_row_count_past_the_buffer_is_refused() {
    let mut enumeration = record_buffer(&[("EventLog", 4)]);
    enumeration.returned = 2;
    assert!(enumerated_rows(&enumeration).is_none());

    let mut enumeration = record_buffer(&[("EventLog", 4)]);
    enumeration.actual = enumeration.used as u32 + 1;
    assert!(enumerated_rows(&enumeration).is_none());
}

#[test]
fn a_name_outside_the_buffer_or_with_a_tab_is_refused() {
    let mut enumeration = record_buffer(&[("EventLog", 4)]);
    let base = enumeration.storage.as_mut_ptr().cast::<u8>();
    let mut item: ENUM_SERVICE_STATUS_PROCESSW =
        unsafe { std::ptr::read_unaligned(base.cast::<ENUM_SERVICE_STATUS_PROCESSW>()) };
    item.lpServiceName = PWSTR(unsafe { base.sub(2) } as *mut u16);
    unsafe {
        std::ptr::write_unaligned(base.cast::<ENUM_SERVICE_STATUS_PROCESSW>(), item);
    }
    assert!(enumerated_rows(&enumeration).is_none());

    let tabbed = record_buffer(&[("bad\tname", 4)]);
    assert!(enumerated_rows(&tabbed).is_none());
}

#[test]
fn counts_separate_stopped_from_every_observed_service() {
    let rows = [row("a", 4), row("b", 1), row("c", 7), row("d", 1)];
    assert_eq!(count_service_states(&rows), Some((4, 2)));

    // An empty enumeration counts nothing.
    assert_eq!(count_service_states(&[]), Some((0, 0)));
}

#[test]
fn counts_refuse_a_duplicate_name_or_an_out_of_range_state() {
    assert_eq!(count_service_states(&[row("a", 4), row("A", 1)]), None);
    // Zero and eight are outside the ServiceController range.
    assert_eq!(count_service_states(&[row("a", 0)]), None);
    assert_eq!(count_service_states(&[row("a", 8)]), None);
}

#[test]
fn the_snapshot_lists_every_row_in_order() {
    let rows = [row("EventLog", 4), row("Dnscache", 1)];
    assert_eq!(snapshot_text(&rows), "EventLog\t4\nDnscache\t1\n");
    assert_eq!(snapshot_text(&[]), "");
}

#[test]
fn the_snapshot_writer_answers_the_required_capacity() {
    let text = "EventLog\t4\n";
    let required = text.len() + 1;

    // A null buffer is not a size query here: it reports the capacity negated.
    assert_eq!(
        unsafe { write_snapshot_text(text, std::ptr::null_mut(), 0) },
        -(required as isize)
    );

    let mut small = vec![0u8; required - 1];
    assert_eq!(
        unsafe { write_snapshot_text(text, small.as_mut_ptr(), small.len()) },
        -(required as isize)
    );

    let mut exact = vec![0u8; required];
    assert_eq!(
        unsafe { write_snapshot_text(text, exact.as_mut_ptr(), exact.len()) },
        text.len() as isize
    );
    assert_eq!(&exact[..text.len()], text.as_bytes());
    assert_eq!(exact[text.len()], 0);
}
