use super::*;
use std::fs;
use std::path::PathBuf;
use std::time::{SystemTime, UNIX_EPOCH};

fn to_wide(s: &str) -> Vec<u16> {
    s.encode_utf16().collect()
}

fn to_wide_nul(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

fn unique_temp_dir(tag: &str) -> PathBuf {
    let nanos = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_nanos())
        .unwrap_or(0);
    let dir = std::env::temp_dir().join(format!(
        "spanky-ipc-sec-test-{tag}-{}-{nanos}",
        std::process::id()
    ));
    let _ = fs::create_dir_all(&dir);
    dir
}

#[test]
fn guid_json_name_accepts_valid_and_rejects_malformed() {
    assert!(is_generated_guid_json_name(&to_wide(
        "0123456789abcdefABCDEF0123456789.json"
    )));
    assert!(is_generated_guid_json_name(&to_wide(
        "ffffffffffffffffffffffffffffffff.JSON"
    )));

    for bad in [
        "overwrite-target.json",
        "0123456789abcdef0123456789abcdef.txt",
        "0123456789abcdef0123456789abcde.json", // 31 hex chars
        "0123456789abcdef0123456789abcdef0.json", // 33 hex chars
        "not-a-guid-valueaaaaaaaaaaaaaaaa.json", // non-hex
        "01234567-89ab-cdef-0123-456789abcdef.json",
        ".json",
        "",
    ] {
        assert!(
            !is_generated_guid_json_name(&to_wide(bad)),
            "unexpectedly accepted {bad:?}"
        );
    }
}

#[test]
fn path_comparison_and_splitting_handle_case_and_drive_roots() {
    assert_eq!(
        equal_path_ordinal_ignore_case(
            &to_wide(r"C:\Temp\Worker-IPC"),
            &to_wide(r"c:\temp\worker-ipc")
        ),
        Some(true)
    );
    assert_eq!(
        equal_path_ordinal_ignore_case(
            &to_wide(r"C:\Temp\Worker-IPC-Prefix"),
            &to_wide(r"C:\Temp\Worker-IPC")
        ),
        Some(false)
    );
    // Identical non-ASCII code units succeed without fallback.
    assert_eq!(
        equal_path_ordinal_ignore_case(
            &to_wide(r"C:\Users\Špánka\ipc"),
            &to_wide(r"c:\users\Špánka\IPC")
        ),
        Some(true)
    );
    // Differing non-ASCII code units defer to managed OrdinalIgnoreCase.
    assert_eq!(
        equal_path_ordinal_ignore_case(
            &to_wide(r"C:\Users\Špánka"),
            &to_wide(r"C:\Users\špánka")
        ),
        None
    );

    let drive_root = to_wide(r"C:\");
    assert_eq!(
        trim_ending_directory_separator(&drive_root),
        &drive_root[..]
    );

    let normal = to_wide(r"C:\Temp\worker-ipc\");
    assert_eq!(
        trim_ending_directory_separator(&normal),
        &to_wide(r"C:\Temp\worker-ipc")[..]
    );

    let root_child = to_wide(r"C:\0123456789abcdef0123456789abcdef.json");
    let (parent, name) = split_parent_and_file_name(&root_child).expect("split drive child");
    assert_eq!(parent, &to_wide(r"C:\")[..]);
    assert_eq!(name, &to_wide("0123456789abcdef0123456789abcdef.json")[..]);
}

#[test]
fn ffi_validates_good_path_and_rejects_unsafe_and_existing_paths() {
    let base = unique_temp_dir("validate");
    let root = base.join("worker-ipc");
    fs::create_dir_all(&root).expect("create root");

    let guid = "0123456789abcdef0123456789abcdef";
    let good = root.join(format!("{guid}.json"));
    let root_w = to_wide_nul(&root.to_string_lossy());
    let good_w = to_wide_nul(&good.to_string_lossy());

    let mut out_buf = vec![0u16; 4096];
    let mut out_len = 0u32;
    let rc = unsafe {
        spanky_worker_ipc_validate_output_path(
            root_w.as_ptr(),
            good_w.as_ptr(),
            out_buf.as_mut_ptr(),
            out_buf.len() as u32,
            &mut out_len,
        )
    };
    assert_eq!(rc, IPC_PATH_VALID);
    let returned = String::from_utf16_lossy(&out_buf[..out_len as usize]);
    assert!(returned.eq_ignore_ascii_case(&good.to_string_lossy()));

    // Nested path rejected.
    let nested = root.join("nested").join(format!("{guid}.json"));
    let nested_w = to_wide_nul(&nested.to_string_lossy());
    let rc_nested = unsafe {
        spanky_worker_ipc_validate_output_path(
            root_w.as_ptr(),
            nested_w.as_ptr(),
            std::ptr::null_mut(),
            0,
            std::ptr::null_mut(),
        )
    };
    assert_eq!(rc_nested, IPC_PATH_INVALID_SHAPE);

    // Sibling prefix path rejected.
    let prefix = base.join("worker-ipc-prefix").join(format!("{guid}.json"));
    let prefix_w = to_wide_nul(&prefix.to_string_lossy());
    let rc_prefix = unsafe {
        spanky_worker_ipc_validate_output_path(
            root_w.as_ptr(),
            prefix_w.as_ptr(),
            std::ptr::null_mut(),
            0,
            std::ptr::null_mut(),
        )
    };
    assert_eq!(rc_prefix, IPC_PATH_INVALID_SHAPE);

    // Non-GUID filename rejected.
    let arbitrary = root.join("overwrite-target.json");
    let arbitrary_w = to_wide_nul(&arbitrary.to_string_lossy());
    let rc_arb = unsafe {
        spanky_worker_ipc_validate_output_path(
            root_w.as_ptr(),
            arbitrary_w.as_ptr(),
            std::ptr::null_mut(),
            0,
            std::ptr::null_mut(),
        )
    };
    assert_eq!(rc_arb, IPC_PATH_INVALID_SHAPE);

    // Existing file rejected (no-clobber).
    fs::write(&good, b"{\"keep\":true}").expect("write existing file");
    let rc_exists = unsafe {
        spanky_worker_ipc_validate_output_path(
            root_w.as_ptr(),
            good_w.as_ptr(),
            std::ptr::null_mut(),
            0,
            std::ptr::null_mut(),
        )
    };
    assert_eq!(rc_exists, IPC_PATH_ALREADY_EXISTS);

    // Existing directory with GUID.json name also rejected.
    let dir_clash = root.join("fedcba9876543210fedcba9876543210.json");
    fs::create_dir_all(&dir_clash).expect("create dir clash");
    let dir_clash_w = to_wide_nul(&dir_clash.to_string_lossy());
    let rc_dir = unsafe {
        spanky_worker_ipc_validate_output_path(
            root_w.as_ptr(),
            dir_clash_w.as_ptr(),
            std::ptr::null_mut(),
            0,
            std::ptr::null_mut(),
        )
    };
    assert_eq!(rc_dir, IPC_PATH_ALREADY_EXISTS);

    // Root itself is safe (ordinary directory).
    assert_eq!(
        unsafe { spanky_worker_ipc_check_safe_root(root_w.as_ptr()) },
        IPC_ROOT_SAFE
    );

    // Non-existent root is safe.
    let missing_w = to_wide_nul(&base.join("does-not-exist").to_string_lossy());
    assert_eq!(
        unsafe { spanky_worker_ipc_check_safe_root(missing_w.as_ptr()) },
        IPC_ROOT_SAFE
    );

    // Null pointers return no verdict safely.
    assert_eq!(
        unsafe { spanky_worker_ipc_check_safe_root(std::ptr::null()) },
        IPC_PATH_NO_VERDICT
    );
    assert_eq!(
        unsafe {
            spanky_worker_ipc_validate_output_path(
                std::ptr::null(),
                good_w.as_ptr(),
                std::ptr::null_mut(),
                0,
                std::ptr::null_mut(),
            )
        },
        IPC_PATH_NO_VERDICT
    );

    let _ = fs::remove_dir_all(&base);
}
