use super::part1::*;
use super::part2::*;

use super::*;

fn to_wide(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

#[test]
fn concurrency_and_trusted_tools() {
    assert_eq!(spanky_proc_concurrency_limit(0), 4);
    assert_eq!(spanky_proc_concurrency_limit(4), 4);
    assert_eq!(spanky_proc_concurrency_limit(10), 5);
    assert_eq!(spanky_proc_concurrency_limit(16), 6);
    assert_eq!(spanky_proc_concurrency_limit(64), 6);

    assert!(is_trusted_windows_tool("cmd.exe", false));
    assert!(is_trusted_windows_tool("POWERSHELL.EXE", false));
    assert!(!is_trusted_windows_tool(r"C:\Windows\System32\cmd.exe", false));
    assert!(is_trusted_windows_tool(r"C:\Windows\System32\cmd.exe", true));
    assert!(!is_trusted_windows_tool("notepad.exe", true));
}

#[test]
fn trusted_path_and_argument_hardening() {
    let sys32 = r"C:\Windows\System32";
    assert_eq!(
        resolve_trusted_path("cmd.exe", sys32).as_deref(),
        Some(r"C:\Windows\System32\cmd.exe")
    );
    assert_eq!(
        resolve_trusted_path("powershell.exe", sys32).as_deref(),
        Some(r"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe")
    );
    assert_eq!(resolve_trusted_path(r"C:\Custom\cmd.exe", sys32), None);
    assert_eq!(resolve_trusted_path("custom.exe", sys32), None);

    assert_eq!(
        harden_arguments(r"C:\Windows\System32\cmd.exe", "/C echo hi").as_deref(),
        Some("/D /C echo hi")
    );
    assert_eq!(
        harden_arguments(r"C:\Windows\System32\cmd.exe", "  /d /c echo hi"),
        None
    );
    assert_eq!(
        harden_arguments(r"C:\Windows\System32\powershell.exe", "-NoProfile"),
        None
    );

    let (path, is_ps) = build_hardened_path(
        r"C:\Windows",
        r"C:\Windows\System32",
        r"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe",
    );
    assert!(is_ps);
    assert_eq!(
        path,
        r"C:\Windows\System32;C:\Windows;C:\Windows\System32\Wbem;C:\Windows\System32\WindowsPowerShell\v1.0"
    );
}

#[test]
fn bounded_append_exit_and_cancellation_classification() {
    assert_eq!(bounded_append_plan(0, 10, 2, 100), Some((APPEND_ACTION_LINE, 10)));
    assert_eq!(bounded_append_plan(95, 10, 2, 100), Some((APPEND_ACTION_TRUNCATED, 5)));
    assert_eq!(bounded_append_plan(100, 10, 2, 100), Some((APPEND_ACTION_SKIP, 0)));
    assert_eq!(bounded_append_plan(-1, 10, 2, 100), None);

    assert_eq!(
        classify_exit(1, 5_000_000, true, 25, 0),
        Some((EXIT_CLASS_ERROR, DETAIL_SOURCE_STDERR, 1200))
    );
    assert_eq!(
        classify_exit(1, 5_000_000, true, 0, 42),
        Some((EXIT_CLASS_ERROR, DETAIL_SOURCE_STDOUT, 1200))
    );
    assert_eq!(
        classify_exit(1, 25_000_000, false, 10, 10),
        Some((EXIT_CLASS_SLOW, DETAIL_SOURCE_NONE, 0))
    );
    assert_eq!(
        classify_exit(0, 20_000_000, true, 0, 10),
        Some((EXIT_CLASS_NORMAL, DETAIL_SOURCE_NONE, 0))
    );
    assert_eq!(
        classify_exit(0, 20_000_001, true, 0, 10),
        Some((EXIT_CLASS_SLOW, DETAIL_SOURCE_NONE, 0))
    );

    assert!(classify_cancellation(false, true, true, true));
    assert!(!classify_cancellation(false, true, false, true));
    assert!(!classify_cancellation(true, true, true, true));
    assert!(classify_cancellation(false, true, false, false));
    assert!(!classify_cancellation(false, false, true, false));
}

#[test]
fn telemetry_and_ffi_roundtrips() {
    let now: i64 = 638_000_000_000_000_000;
    assert!(is_telemetry_enabled(true, now - 1000, now, ""));
    assert!(!is_telemetry_enabled(
        true,
        now - TELEMETRY_SENTINEL_MAX_AGE_TICKS - 1,
        now,
        ""
    ));
    assert!(is_telemetry_enabled(false, 0, now, "1"));
    assert!(!is_telemetry_enabled(false, 0, now, "0"));

    unsafe {
        let cmd = to_wide("cmd.exe");
        let sys32 = to_wide(r"C:\Windows\System32");
        let mut req = 99u8;
        let mut tiny = [0u8; 4];
        let need = spanky_proc_resolve_trusted_path_utf8(
            cmd.as_ptr(),
            sys32.as_ptr(),
            tiny.as_mut_ptr(),
            tiny.len(),
            &mut req,
        );
        assert!(need <= -2);
        assert_eq!(req, 1);

        let mut buf = vec![0u8; (-need) as usize];
        let written = spanky_proc_resolve_trusted_path_utf8(
            cmd.as_ptr(),
            sys32.as_ptr(),
            buf.as_mut_ptr(),
            buf.len(),
            &mut req,
        );
        assert_eq!(
            std::str::from_utf8(&buf[..written as usize]).ok(),
            Some(r"C:\Windows\System32\cmd.exe")
        );

        let args = to_wide("/C echo ok");
        let mut modified = 99u8;
        let mut arg_buf = vec![0u8; 64];
        let arg_len = spanky_proc_harden_arguments_utf8(
            cmd.as_ptr(),
            args.as_ptr(),
            arg_buf.as_mut_ptr(),
            arg_buf.len(),
            &mut modified,
        );
        assert_eq!(modified, 1);
        assert_eq!(
            std::str::from_utf8(&arg_buf[..arg_len as usize]).ok(),
            Some("/D /C echo ok")
        );

        let mut copy_len = -1i32;
        assert_eq!(spanky_proc_bounded_append_plan(10, 5, 2, 100, &mut copy_len), 1);
        assert_eq!(copy_len, 5);

        let mut src = 99u8;
        let mut max_c = -1i32;
        assert_eq!(
            spanky_proc_classify_exit(5, 100, 1, 12, 0, &mut src, &mut max_c),
            1
        );
        assert_eq!(src, DETAIL_SOURCE_STDERR);
        assert_eq!(max_c, 1200);
        assert_eq!(
            spanky_proc_classify_exit(5, 100, 2, 12, 0, &mut src, &mut max_c),
            -1
        );

        assert_eq!(spanky_proc_classify_cancellation(0, 1, 1, 1), 1);
        assert_eq!(spanky_proc_classify_cancellation(2, 1, 1, 1), -1);

        let one = to_wide("1");
        assert_eq!(spanky_proc_is_telemetry_enabled(0, 0, now, one.as_ptr()), 1);
        assert_eq!(spanky_proc_is_telemetry_enabled(2, 0, now, one.as_ptr()), -1);
    }
}
