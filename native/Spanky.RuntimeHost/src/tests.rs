use super::*;

#[test]
fn the_win32_error_helper_unpacks_only_the_win32_facility() {
    assert_eq!(win32_error::win32_code(0x8007_0005_u32 as i32), 5);
    assert_eq!(win32_error::win32_code(0x8007_0020_u32 as i32), 32);
    // A genuine COM status keeps its code.
    assert_eq!(
        win32_error::win32_code(0x8004_130F_u32 as i32),
        0x8004_130F_u32 as i32
    );
    // A bare Win32 number is passed through untouched.
    assert_eq!(win32_error::win32_code(87), 87);
    assert_eq!(win32_error::win32_code(0), 0);
}

#[test]
fn an_unpacked_access_denial_classifies_as_a_permission_error() {
    let code = win32_error::win32_code(0x8007_0005_u32 as i32);
    assert_eq!(
        std::io::Error::from_raw_os_error(code).kind(),
        std::io::ErrorKind::PermissionDenied
    );
}

#[test]
fn the_crate_root_exposes_the_recently_ported_modules() {
    // The ABI floor guarded by the loader.
    assert_eq!(native::MIN_ABI, 0x000D_6E00);
    // Power plan guard entry points, added when the .cmd scripts moved into the
    // host.
    assert_eq!(power_plan_guard::FLAG, "--power-plan-guard");
    assert_eq!(power_plan_guard::EXIT_INVALID_REQUEST, 1);
    assert_eq!(power_plan_guard::EXIT_PLAN_MISSING, 2);
    assert_eq!(power_plan_guard::EXIT_SETTING_FAILED, 3);
    assert_eq!(power_plan_guard::EXIT_ACTIVE_MISMATCH, 4);
    // The process module answers for this very test binary.
    assert_eq!(process::current_process_id(), std::process::id());
}
