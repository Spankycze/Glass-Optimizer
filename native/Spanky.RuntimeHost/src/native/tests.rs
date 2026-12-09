use super::load::load_module;
use super::policy::{is_missing_task_hresult, verdict};
use super::snapshot::{read_utf8_snapshot, MAX_CIM_TEXT};
use super::*;
use std::io::ErrorKind;
use std::path::Path;

#[test]
fn the_abi_floor_is_pinned() {
    assert_eq!(MIN_ABI, 0x000D_6E00);
}

#[test]
fn a_snapshot_that_fits_in_the_first_buffer_is_returned_untouched() {
    let payload = b"{\"ok\":true}";
    let text = read_utf8_snapshot(|buffer, capacity| {
        assert_eq!(capacity, 16 * 1024);
        // SAFETY: the caller hands over a buffer of the announced capacity.
        unsafe { std::ptr::copy_nonoverlapping(payload.as_ptr(), buffer, payload.len()) };
        payload.len() as isize
    })
    .unwrap();
    assert_eq!(text, "{\"ok\":true}");
}

#[test]
fn a_snapshot_that_outgrew_the_buffer_is_probed_once_and_refilled() {
    let payload = "žluťoučký kůň";
    let bytes = payload.as_bytes();
    let mut calls = 0;
    let text = read_utf8_snapshot(|buffer, capacity| {
        calls += 1;
        match calls {
            // First read: the fixed buffer is too small.
            1 => {
                assert_eq!(capacity, 16 * 1024);
                assert!(!buffer.is_null());
                -2
            }
            // Second call is the null size probe.
            2 => {
                assert!(buffer.is_null());
                assert_eq!(capacity, 0);
                -(bytes.len() as isize)
            }
            // Third call refills the probed buffer exactly.
            _ => {
                assert_eq!(capacity, bytes.len());
                // SAFETY: the probed capacity covers the payload exactly.
                unsafe { std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len()) };
                bytes.len() as isize
            }
        }
    })
    .unwrap();
    assert_eq!(text, payload);
    assert_eq!(calls, 3);
}

#[test]
fn an_unavailable_snapshot_is_not_found() {
    let error = read_utf8_snapshot(|_, _| -1).unwrap_err();
    assert_eq!(error.kind(), ErrorKind::NotFound);
}

#[test]
fn a_probe_that_reports_no_required_size_is_unavailable() {
    let error = read_utf8_snapshot(|_, capacity| if capacity == 0 { 0 } else { -2 }).unwrap_err();
    assert_eq!(error.kind(), ErrorKind::NotFound);
}

#[test]
fn a_snapshot_above_the_runtime_host_limit_is_refused() {
    let error = read_utf8_snapshot(|_, _| -((MAX_CIM_TEXT as isize) + 1)).unwrap_err();
    assert_eq!(error.kind(), ErrorKind::InvalidData);
}

#[test]
fn a_snapshot_that_changes_underneath_is_refused() {
    let mut calls = 0;
    let error = read_utf8_snapshot(|_, capacity| {
        calls += 1;
        match calls {
            1 => -2,
            2 => -8,
            // The refill claims more bytes than the probed buffer holds.
            _ => (capacity + 1) as isize,
        }
    })
    .unwrap_err();
    assert_eq!(error.kind(), ErrorKind::InvalidData);
}

#[test]
fn a_non_utf8_snapshot_is_refused() {
    let error = read_utf8_snapshot(|buffer, _| {
        // SAFETY: the caller hands over a buffer of at least one byte.
        unsafe { *buffer = 0xFF };
        1
    })
    .unwrap_err();
    assert_eq!(error.kind(), ErrorKind::InvalidData);
}

#[test]
fn the_policy_verdict_is_tri_state() {
    assert!(!verdict(0).unwrap());
    assert!(verdict(1).unwrap());
    assert_eq!(verdict(2).unwrap_err().kind(), ErrorKind::InvalidData);
    assert_eq!(verdict(-1).unwrap_err().kind(), ErrorKind::InvalidData);
}

#[test]
fn only_the_provable_absence_trio_authorizes_task_registration() {
    assert!(is_missing_task_hresult(0x8007_0002_u32 as i32));
    assert!(is_missing_task_hresult(0x8007_0003_u32 as i32));
    assert!(is_missing_task_hresult(0x8004_130F_u32 as i32));
    // Generic "not found" and the scheduler's own not-found code stay refusals.
    assert!(!is_missing_task_hresult(0x8007_0490_u32 as i32));
    assert!(!is_missing_task_hresult(0x8004_1012_u32 as i32));
    assert!(!is_missing_task_hresult(0));
}

#[test]
fn loading_a_missing_library_reports_a_windows_error() {
    let result = NativeCore::load_from(Path::new("Z:\\missing\\Spanky.NativeCore.dll"));
    let error = match result {
        Ok(_) => panic!("a missing library must not load"),
        Err(error) => error,
    };
    assert!(error.raw_os_error().is_some(), "{error}");
}

#[test]
fn an_abi_below_the_floor_is_unsupported() {
    unsafe extern "C" fn below() -> u32 {
        MIN_ABI - 1
    }
    unsafe extern "C" fn exact() -> u32 {
        MIN_ABI
    }
    let error = super::load::checked_abi_version(below).unwrap_err();
    assert_eq!(error.kind(), ErrorKind::Unsupported);
    assert!(error.to_string().contains("is below"), "{error}");
    assert_eq!(super::load::checked_abi_version(exact).unwrap(), MIN_ABI);
}

#[test]
fn a_required_export_names_the_symbol_it_lacked() {
    let system_root = std::env::var_os("SystemRoot").expect("SystemRoot");
    let kernel = Path::new(&system_root)
        .join("System32")
        .join("kernel32.dll");
    let module = load_module(&kernel).expect("kernel32");
    // SAFETY: kernel32 is a loaded module; the handle is freed below.
    let result: std::io::Result<super::NativeVersion> =
        super::exports::required(module, "spanky_no_such_export");
    // SAFETY: this test owns the reference added by load_module.
    unsafe { windows::Win32::Foundation::FreeLibrary(module) }.expect("free kernel32");
    let error = result.unwrap_err();
    assert_eq!(error.kind(), ErrorKind::NotFound);
    assert!(
        error.to_string().contains("spanky_no_such_export"),
        "{error}"
    );
}
