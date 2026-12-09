//! Coverage for the `process.rs` paths the recent commits touched: the token
//! size-probe HRESULT, the "process vanished" `ERROR_INVALID_PARAMETER`
//! tolerance and the `win32_error` mapping that replaced bare HRESULTs.

use windows::Win32::Foundation::FILETIME;

use super::*;

#[test]
fn a_process_that_cannot_be_opened_is_absence_not_an_error() {
    assert_eq!(try_process_identity(0).expect("null PID"), None);
    // Neexistující PID hlásí `OpenProcess` jako `0x80070057`; bez rozbalení
    // HRESULTu by se absence vrátila jako skutečná I/O chyba.
    assert_eq!(
        try_process_identity(u32::MAX).expect("neexistující PID"),
        None
    );
}

#[test]
fn the_current_identity_describes_this_test_binary() {
    let identity = try_process_identity(current_process_id())
        .expect("vlastní proces")
        .expect("vlastní proces musí existovat");
    assert_eq!(identity.process_id, std::process::id());
    let executable = std::env::current_exe().expect("current exe");
    assert_eq!(
        identity
            .executable_path
            .to_string_lossy()
            .to_ascii_lowercase(),
        executable.to_string_lossy().to_ascii_lowercase()
    );
    assert_eq!(
        identity.name.to_ascii_lowercase(),
        executable
            .file_stem()
            .expect("exe stem")
            .to_string_lossy()
            .to_ascii_lowercase()
    );
    assert!(identity.started_utc > 0, "čas spuštění chybí");
}

#[test]
fn the_token_size_probe_is_not_a_failure() {
    // GetTokenInformation s null bufferem vždy vrací ERROR_INSUFFICIENT_BUFFER
    // (0x8007007A, ne holých 122); špatné porovnání shodilo čtení SID.
    let sid = current_user_sid().expect("current user SID");
    assert!(sid.starts_with("S-1-"), "neočekávaný SID: {sid}");
}

#[test]
fn local_system_matches_the_system_sid() {
    let system = current_user_sid().expect("current user SID") == "S-1-5-18";
    assert_eq!(is_local_system().expect("local system"), system);
}

#[test]
fn session_and_elevation_read_from_the_current_token() {
    assert!(current_session_id().is_ok());
    let _elevated = is_elevated().expect("current token elevation");
}

#[test]
fn filetime_ticks_keep_the_high_word_above_the_low_word() {
    let value = FILETIME {
        dwLowDateTime: 0x89AB_CDEF,
        dwHighDateTime: 0x0123_4567,
    };
    assert_eq!(filetime_to_ticks(value), 0x0123_4567_89AB_CDEF);
    assert_eq!(filetime_to_ticks(FILETIME::default()), 0);
}
