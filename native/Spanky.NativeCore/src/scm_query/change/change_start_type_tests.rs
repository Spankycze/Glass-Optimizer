use super::spanky_change_service_start_type;

#[test]
fn rejects_invalid_arguments_and_reports_win32_error_for_missing_service() {
    let mut err = -1;
    assert_eq!(
        unsafe { spanky_change_service_start_type(std::ptr::null(), 3, &mut err) },
        -1
    );
    let empty = [0u16];
    assert_eq!(
        unsafe { spanky_change_service_start_type(empty.as_ptr(), 3, &mut err) },
        -1
    );
    let missing: Vec<u16> = "__SpankyNonExistentSvc42__"
        .encode_utf16()
        .chain(std::iter::once(0))
        .collect();
    assert_eq!(
        unsafe { spanky_change_service_start_type(missing.as_ptr(), 99, &mut err) },
        -1
    );
    let rc = unsafe { spanky_change_service_start_type(missing.as_ptr(), 3, &mut err) };
    assert_eq!(rc, 0);
    // ERROR_SERVICE_DOES_NOT_EXIST (1060) or ERROR_ACCESS_DENIED (5) when non-elevated.
    assert!(
        err == 1060 || err == 5,
        "expected Win32 error 1060 or 5, got {err}"
    );
}
