use super::{
    emit_registry_row, hive_handle, read_registry_argument, registry_path_from_text,
    registry_path_from_units, registry_value_names,
};

fn wide(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

#[test]
fn hive_ordinals_map_to_their_roots_and_anything_else_is_no_verdict() {
    for hive in 0..4 {
        assert!(hive_handle(hive).is_some(), "hive {hive} must map");
    }
    assert!(hive_handle(4).is_none());
    assert!(hive_handle(-1).is_none());
}

#[test]
fn a_null_argument_is_no_verdict() {
    assert!(unsafe { read_registry_argument(std::ptr::null(), 32_767) }.is_none());
}

#[test]
fn a_path_is_kept_up_to_its_limit_and_refused_one_unit_past_it() {
    let at_limit = wide("ABCD");
    let past_limit = wide("ABCDE");
    let read = |units: &[u16]| unsafe { read_registry_argument(units.as_ptr(), 4) };
    assert_eq!(
        read(&at_limit),
        Some("ABCD".encode_utf16().collect::<Vec<u16>>())
    );
    assert!(read(&past_limit).is_none());
}

#[test]
fn control_characters_are_refused_rather_than_passed_on() {
    for refused in ['\u{1f}', '\u{7f}'] {
        let units = wide(&format!("SOFTWARE{refused}X"));
        assert!(
            unsafe { read_registry_argument(units.as_ptr(), 32_767) }.is_none(),
            "0x{:x} must be refused",
            refused as u32
        );
    }
}

#[test]
fn an_empty_argument_is_read_as_empty_and_decided_by_the_caller_rule() {
    let units = wide("");
    assert_eq!(
        unsafe { read_registry_argument(units.as_ptr(), 16_383) },
        Some(Vec::new())
    );
}

#[test]
fn an_empty_path_names_no_key_and_a_dot_only_path_names_none_either() {
    assert!(registry_path_from_units(&[]).is_none());
    assert!(registry_path_from_units(&[0x2e, 0x2e, 0x2e]).is_none());
    assert_eq!(
        registry_path_from_units(&"SOFTWARE".encode_utf16().collect::<Vec<u16>>()),
        Some("SOFTWARE".to_string())
    );
}

#[test]
fn a_row_reports_its_exact_negative_capacity_before_any_write() {
    let row = "REG_SZ\tvalue";
    assert_eq!(
        unsafe { emit_registry_row(row, std::ptr::null_mut(), 0) },
        -13
    );
    let mut small = [0u8; 4];
    assert_eq!(
        unsafe { emit_registry_row(row, small.as_mut_ptr(), small.len()) },
        -13
    );
}

#[test]
fn a_row_fits_with_its_terminator_and_answers_its_byte_count() {
    let row = "REG_SZ\tvalue";
    let mut buffer = [0xffu8; 32];
    let written = unsafe { emit_registry_row(row, buffer.as_mut_ptr(), buffer.len()) };
    assert_eq!(written, 12);
    assert_eq!(&buffer[..12], row.as_bytes());
    assert_eq!(buffer[12], 0);
    assert_eq!(buffer[13], 0xff);
}

#[test]
fn dot_only_and_control_character_text_names_no_key() {
    for refused in ["", ".", "...", "A\u{1f}B", "A\u{7f}B"] {
        assert!(
            registry_path_from_text(refused).is_none(),
            "{refused:?} must be refused"
        );
    }
    assert_eq!(registry_path_from_text("SOFTWARE"), Some("SOFTWARE"));
}

#[test]
fn a_name_list_splits_on_newlines_in_request_order() {
    assert_eq!(
        registry_value_names("First\nSecond"),
        Some(vec!["First".to_string(), "Second".to_string()])
    );
}

#[test]
fn a_name_list_no_open_could_answer_is_no_verdict() {
    assert!(registry_value_names("First\n").is_none());
    assert!(registry_value_names("").is_none());
    assert!(registry_value_names(&vec!["Name"; 65].join("\n")).is_none());
    assert!(registry_value_names(&"N".repeat(16_384)).is_none());
    assert_eq!(
        registry_value_names(&"N".repeat(16_383)).map(|names| names.len()),
        Some(1)
    );
    assert!(registry_value_names("A\u{1f}B").is_none());
}
