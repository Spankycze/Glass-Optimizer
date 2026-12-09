use super::*;

fn units(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

fn key_name(text: &str) -> Option<String> {
    let wide = units(text);
    unsafe { service_key_name(wide.as_ptr()) }
}

#[test]
fn a_service_name_is_refused_when_it_could_reshape_the_path() {
    assert_eq!(key_name("EventLog").as_deref(), Some("EventLog"));
    // A space is legal inside a service key name.
    assert_eq!(key_name("Some Service").as_deref(), Some("Some Service"));

    for name in [
        "",
        "...",
        "trailing ",
        "back\\slash",
        "forward/slash",
        "colon:name",
        "wild*card",
        "question?mark",
        "quote\"name",
        "angle<bracket>",
        "pipe|name",
        "tab\tname",
        "line\nbreak",
    ] {
        assert_eq!(key_name(name), None, "{name:?}");
    }
}

#[test]
fn the_name_length_limit_is_255_units() {
    assert!(key_name(&"a".repeat(255)).is_some());
    assert_eq!(key_name(&"a".repeat(256)), None);
}

#[test]
fn the_row_writer_answers_the_required_capacity() {
    let text = "EventLog\tx\t1\t2\t3\t-\n";
    let required = text.len() + 1;

    // A null buffer is not a size query here: it reports the capacity negated.
    assert_eq!(
        unsafe { write_row_text(text, std::ptr::null_mut(), 0) },
        -(required as isize)
    );

    let mut small = vec![0u8; required - 1];
    assert_eq!(
        unsafe { write_row_text(text, small.as_mut_ptr(), small.len()) },
        -(required as isize)
    );

    let mut exact = vec![0u8; required];
    assert_eq!(
        unsafe { write_row_text(text, exact.as_mut_ptr(), exact.len()) },
        text.len() as isize
    );
    assert_eq!(&exact[..text.len()], text.as_bytes());
    assert_eq!(exact[text.len()], 0);
}

#[test]
fn the_row_carries_dashes_for_values_that_were_not_read() {
    let row = service_row("EventLog", ServiceValues::default());
    assert_eq!(row, "EventLog\t-\t-\t-\t-\t-\n");

    let values = ServiceValues {
        image: Some("C:\\x.exe".to_string()),
        kind: Some(0x20),
        start: Some(2),
        enum_count: Some(0),
        dll: Some("C:\\y.dll".to_string()),
    };
    assert_eq!(
        service_row("EventLog", values),
        "EventLog\tC:\\x.exe\t32\t2\t0\tC:\\y.dll\n"
    );
}

#[test]
fn a_missing_value_is_a_dash_cell() {
    assert_eq!(service_string_cell(None), "-");
    assert_eq!(service_string_cell(Some("text".to_string())), "text");
    assert_eq!(service_dword_cell(None), "-");
    assert_eq!(service_dword_cell(Some(4)), "4");
}

#[test]
fn a_real_service_key_opens_and_a_missing_one_does_not() {
    assert!(open_service_key("EventLog").is_some());
    assert!(open_service_key("__SpankyNonExistentService42__").is_none());
}

#[test]
fn only_the_requested_fields_are_read() {
    let key = open_service_key("EventLog").expect("EventLog key");
    let values = unsafe { read_service_values(key, SERVICE_FIELD_START) };
    let _ = unsafe { RegCloseKey(key) };

    assert!(values.start.is_some());
    assert!(values.image.is_none());
    assert!(values.kind.is_none());
    assert!(values.enum_count.is_none());
    assert!(values.dll.is_none());
}

#[test]
fn a_child_key_that_does_not_exist_reads_as_absent() {
    let key = open_service_key("EventLog").expect("EventLog key");
    let missing = unsafe {
        read_child_dword(
            key,
            "__SpankyNoSuchChild__",
            PCWSTR(windows::core::w!("Count").as_ptr()),
        )
    };
    let missing_dll = unsafe {
        read_child_string(
            key,
            "__SpankyNoSuchChild__",
            PCWSTR(windows::core::w!("ServiceDll").as_ptr()),
            &mut Vec::new(),
        )
    };
    let _ = unsafe { RegCloseKey(key) };

    assert_eq!(missing, None);
    assert_eq!(missing_dll, None);
}
