use super::api::report;
use super::verify::wide_path;
use super::*;

#[test]
fn bad_arguments_are_refused_before_any_windows_call() {
    assert_eq!(
        unsafe { signer_metadata("", std::ptr::null_mut(), 0, std::ptr::null_mut()) },
        METADATA_BAD_ARGS
    );
    assert_eq!(
        unsafe { verify("", std::ptr::null_mut(), 0, std::ptr::null_mut()) },
        REFUSED_ARGS
    );
    assert_eq!(is_signed(""), PROBE_BAD_ARGS);
}

#[test]
fn a_missing_status_pointer_is_tolerated_and_a_present_one_gets_the_code() {
    report(std::ptr::null_mut(), 7);
    let mut status = 0u32;
    report(&mut status, 0x800B_0100);
    assert_eq!(status, 0x800B_0100);
}

#[test]
fn wide_path_is_nul_terminated_utf16() {
    assert_eq!(wide_path("A"), [0x41, 0]);
    assert_eq!(wide_path("\u{2c4}"), [0x2c4, 0]);
    assert_eq!(wide_path("AB"), [0x41, 0x42, 0]);
}
