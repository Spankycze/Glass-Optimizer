use super::*;
#[test]
fn filetime_ticks_join_the_high_and_low_words() {
    use windows::Win32::Foundation::FILETIME;
    let value = FILETIME {
        dwLowDateTime: 0x1234_5678,
        dwHighDateTime: 0x0000_0001,
    };
    assert_eq!(filetime_to_ticks(value), 0x0000_0001_1234_5678);
    let zero = FILETIME {
        dwLowDateTime: 0,
        dwHighDateTime: 0,
    };
    assert_eq!(filetime_to_ticks(zero), 0);
    // The full 64-bit range is preserved, sign included, because the ABI carries
    // the raw FILETIME as i64.
    let full = FILETIME {
        dwLowDateTime: u32::MAX,
        dwHighDateTime: u32::MAX,
    };
    assert_eq!(filetime_to_ticks(full), -1);
}

#[test]
fn the_current_process_identity_describes_this_test_binary() {
    let process_id = current_process_id();
    assert_eq!(process_id, std::process::id());
    let identity = try_process_identity(process_id)
        .unwrap()
        .expect("own process identity");
    assert_eq!(identity.process_id, process_id);
    // The identity must name the running test binary, not another process.
    let running = std::env::current_exe().unwrap();
    assert_eq!(
        identity.executable_path.file_name(),
        running.file_name(),
        "the identity must name the running binary"
    );
    assert!(!identity.name.is_empty());
    assert!(identity.started_utc > 0, "{}", identity.started_utc);
}

#[test]
fn an_absent_process_is_none_and_not_an_error() {
    assert!(try_process_identity(0).unwrap().is_none());
    // No process can hold the highest possible id, so this is the vanished-PID
    // path rather than a missing-permission error.
    assert!(try_process_identity(u32::MAX).unwrap().is_none());
}

#[test]
fn the_privilege_and_session_probes_answer_without_failing() {
    let session = current_session_id().unwrap();
    assert!(session < u32::MAX);
    let sid = current_user_sid().unwrap();
    assert!(sid.starts_with("S-1-5-"), "{sid}");
    assert_eq!(is_local_system().unwrap(), sid == "S-1-5-18");
    assert!(!is_local_system().unwrap(), "tests do not run as SYSTEM");
    assert!(is_elevated().is_ok());
}

#[test]
fn the_current_handle_is_usable_and_the_low_overhead_setup_is_idempotent() {
    configure_low_overhead_process();
    configure_low_overhead_process();
    // GetCurrentProcess returns the -1 pseudo-handle, which is stable for the
    // whole process and is never closed.
    let handle = current_process_handle();
    assert_eq!(handle, current_process_handle());
    assert_eq!(handle.0 as isize, -1);
}

#[test]
fn a_vanished_process_is_reported_as_absence() {
    // An id inside the boot range that no live process can hold.
    assert!(try_process_identity(u32::MAX - 7).unwrap().is_none());
}
