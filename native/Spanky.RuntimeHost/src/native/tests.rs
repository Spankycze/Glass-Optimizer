use super::tasks::is_missing_task_hresult;
use super::*;

#[test]
fn absence_trio_authorizes_task_registration() {
    // Stejná trojice jako managed IsProvablyAbsentTaskError: jen prokazatelná
    // absence smí povolit zápis vlastní úlohy plánovače.
    assert!(is_missing_task_hresult(0x8007_0002_u32 as i32)); // ERROR_FILE_NOT_FOUND
    assert!(is_missing_task_hresult(0x8007_0003_u32 as i32)); // ERROR_PATH_NOT_FOUND
    assert!(is_missing_task_hresult(0x8004_130F_u32 as i32)); // SCHED_E_UNKNOWN_OBJECT
}

#[test]
fn generic_not_found_and_service_failures_stay_refusals() {
    for value in [
        0,                      // S_OK
        0x0000_0001,            // S_FALSE
        0x8007_0005_u32 as i32, // ERROR_ACCESS_DENIED
        0x8007_0490_u32 as i32, // ERROR_NOT_FOUND
        0x8004_1325_u32 as i32, // SCHED_E_TASK_NOT_FOUND
        0x8000_4005_u32 as i32, // E_FAIL
    ] {
        assert!(
            !is_missing_task_hresult(value),
            "0x{:08X} nesmí povolit registraci úlohy",
            value as u32
        );
    }
}

#[test]
fn missing_native_core_keeps_the_bare_win32_code() {
    // LoadLibraryExW vrací HRESULT_FROM_WIN32; do io::Error musí jít holý kód
    // (126), jinak log i kind() dostanou záporné číslo HRESULTu.
    const ERROR_MOD_NOT_FOUND: i32 = 126;
    let missing = std::env::temp_dir().join("spanky-missing-native-core-test-only.dll");
    let Err(error) = NativeCore::load_from(&missing) else {
        panic!("missing NativeCore must fail to load");
    };
    assert_eq!(error.raw_os_error(), Some(ERROR_MOD_NOT_FOUND), "{error}");
}
