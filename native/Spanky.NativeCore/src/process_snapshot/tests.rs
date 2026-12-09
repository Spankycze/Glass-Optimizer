use super::named::{spanky_get_named_process_aggregate_utf8, spanky_get_named_process_ids_utf8};
use super::process_image_stem;

fn stem(name: &str) -> String {
    let units: Vec<u16> = name.encode_utf16().collect();
    String::from_utf16_lossy(process_image_stem(&units))
}

#[test]
fn image_stem_drops_only_the_last_extension() {
    assert_eq!(stem("explorer.exe"), "explorer");
    assert_eq!(stem("app.part02.exe"), "app.part02");
    assert_eq!(stem("noextension"), "noextension");
    // A leading dot is not a separator; stripping it would leave an empty name.
    assert_eq!(stem(".hidden"), ".hidden");
}

#[test]
fn named_process_exports_reject_missing_arguments() {
    let mut buffer = [0u8; 16];
    let missing = std::ptr::null();
    let ids =
        unsafe { spanky_get_named_process_ids_utf8(buffer.as_mut_ptr(), buffer.len(), missing, 8) };
    assert_eq!(ids, -1);
    let aggregate = unsafe {
        spanky_get_named_process_aggregate_utf8(buffer.as_mut_ptr(), buffer.len(), missing, 8, 3)
    };
    assert_eq!(aggregate, -1);
}

#[test]
fn an_empty_name_set_asks_for_no_rows() {
    let names = b"
  
";
    let answer = unsafe {
        spanky_get_named_process_aggregate_utf8(
            std::ptr::null_mut(),
            0,
            names.as_ptr(),
            names.len(),
            3,
        )
    };
    assert_eq!(answer, 0);
}
