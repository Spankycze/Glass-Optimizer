use super::{
    normalise_version_path, read_version_path_argument, version_info_cells, version_row,
    with_extended_prefix,
};

fn wide(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

#[test]
fn a_null_or_empty_path_argument_is_no_verdict() {
    assert!(unsafe { read_version_path_argument(std::ptr::null()) }.is_none());
    let empty = wide("");
    assert!(unsafe { read_version_path_argument(empty.as_ptr()) }.is_none());
}

#[test]
fn a_tab_survives_the_path_argument_and_other_control_characters_do_not() {
    let tabbed = wide("C:\\Program\tFiles\\app.exe");
    assert_eq!(
        unsafe { read_version_path_argument(tabbed.as_ptr()) },
        Some("C:\\Program\tFiles\\app.exe".to_string())
    );
    for refused in ['\u{1f}', '\u{7f}', '\n'] {
        let units = wide(&format!("C:\\dir{refused}app.exe"));
        assert!(
            unsafe { read_version_path_argument(units.as_ptr()) }.is_none(),
            "0x{:x} must be refused",
            refused as u32
        );
    }
}

#[test]
fn a_path_argument_at_the_limit_is_kept_and_one_unit_past_it_is_refused() {
    let mut at_limit: Vec<u16> = vec![b'A' as u16; 32_767];
    at_limit.push(0);
    assert_eq!(
        unsafe { read_version_path_argument(at_limit.as_ptr()) }.map(|text| text.len()),
        Some(32_767)
    );
    let mut past_limit: Vec<u16> = vec![b'A' as u16; 32_768];
    past_limit.push(0);
    assert!(unsafe { read_version_path_argument(past_limit.as_ptr()) }.is_none());
}

#[test]
fn normalising_rewrites_forward_slashes_and_drops_trailing_separators() {
    assert_eq!(
        normalise_version_path("C:/Windows/System32/"),
        r"C:\Windows\System32"
    );
    assert_eq!(
        normalise_version_path("C:/Windows//System32"),
        r"C:\Windows\\System32"
    );
}

#[test]
fn a_drive_root_keeps_its_separator() {
    assert_eq!(normalise_version_path("C:/"), "C:\\");
    assert_eq!(normalise_version_path("C:\\\\"), "C:\\");
}

#[test]
fn the_extended_prefix_is_added_only_to_a_long_normalised_path() {
    let long = format!("C:\\{}", "a".repeat(260));
    assert_eq!(with_extended_prefix(long.clone()), format!("\\\\?\\{long}"));
    let long_relative = format!("C:\\..\\{}", "a".repeat(260));
    assert_eq!(with_extended_prefix(long_relative.clone()), long_relative);
    let already = format!("\\\\?\\{long}");
    assert_eq!(with_extended_prefix(already.clone()), already);
    assert_eq!(
        with_extended_prefix("C:\\app.exe".to_string()),
        "C:\\app.exe"
    );
}

#[test]
fn an_unreachable_file_has_no_version_cells() {
    assert!(version_info_cells(r"C:\Windows\__spanky_missing__\app.exe").is_none());
}

#[test]
fn a_relative_or_missing_file_is_no_verdict() {
    let relative = wide("app.exe");
    assert!(unsafe { version_row(relative.as_ptr()) }.is_none());
    let missing = wide(r"C:\Windows\__spanky_missing__\app.exe");
    assert!(unsafe { version_row(missing.as_ptr()) }.is_none());
    assert!(unsafe { version_row(std::ptr::null()) }.is_none());
}
