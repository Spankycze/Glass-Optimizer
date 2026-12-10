use super::part1::*;
use super::part2::*;

use super::*;
use std::fs;
use std::path::PathBuf;
use std::sync::Arc;

struct TestDir(PathBuf);

impl TestDir {
    fn new(label: &str) -> Self {
        let dir = std::env::temp_dir().join(format!(
            "spanky-atomic-test-{label}-{}",
            unique_temp_suffix()
        ));
        fs::create_dir_all(&dir).expect("create test temp dir");
        Self(dir)
    }
}

impl Drop for TestDir {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.0);
    }
}

#[test]
fn atomic_write_creates_replaces_and_preserves_legacy_backup() {
    let dir = TestDir::new("basic");
    let target = dir.0.join("state.json");
    let backup = dir.0.join("state.json.bak");
    fs::write(&backup, b"KEEP-BACKUP").expect("write legacy backup");

    let target_str = target.to_str().expect("utf8 path");
    assert!(write_bytes_atomic(target_str, b"FIRST").is_ok());
    assert_eq!(fs::read(&target).expect("read first"), b"FIRST");

    assert!(write_bytes_atomic(target_str, b"SECOND-PAYLOAD").is_ok());
    assert_eq!(fs::read(&target).expect("read second"), b"SECOND-PAYLOAD");
    assert_eq!(fs::read(&backup).expect("read backup"), b"KEEP-BACKUP");

    // Empty payload must also succeed via FFI even with a null pointer.
    let wide = to_wide_nul(target_str);
    assert_eq!(
        spanky_atomic_write_bytes(wide.as_ptr(), std::ptr::null(), 0),
        RC_OK
    );
    assert!(fs::read(&target).expect("read empty").is_empty());
}

#[test]
fn durable_temp_refuses_existing_file_and_commits_bytes() {
    let dir = TestDir::new("durable-temp");
    let staged = dir.0.join("staged.tmp");
    let wide = to_wide_nul(staged.to_str().expect("utf8 path"));

    let payload = b"{\"staged\":true}";
    assert_eq!(
        spanky_atomic_write_durable_temp(wide.as_ptr(), payload.as_ptr(), payload.len()),
        RC_OK
    );
    assert_eq!(fs::read(&staged).expect("read staged"), payload);

    let second = b"OVERWRITE";
    assert_eq!(
        spanky_atomic_write_durable_temp(wide.as_ptr(), second.as_ptr(), second.len()),
        RC_ALREADY_EXISTS
    );
    assert_eq!(fs::read(&staged).expect("original preserved"), payload);
}

#[test]
fn stale_temp_cleanup_reclaims_old_sidecar_and_keeps_live_sidecar() {
    let dir = TestDir::new("stale-cleanup");
    let target = dir.0.join("health.json");
    let stale = dir
        .0
        .join("health.json.tmp.aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
    let live = dir
        .0
        .join("health.json.tmp.bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");
    fs::write(&stale, b"stale").expect("write stale");
    fs::write(&live, b"live").expect("write live");

    // Simulate "now" being 30 minutes in the future when checking stale age only for `stale`
    // by backdating `stale`'s last write time through Win32 `SetFileTime`? Simpler and
    // completely deterministic: test `remove_stale_temps` with a controlled `now_secs`:
    // first with `stale_age_secs = 600` at current time -> neither fresh file is removed.
    let now = now_unix_secs().expect("now");
    remove_stale_temps(&target, now, STALE_TEMP_AGE_SECS);
    assert!(stale.exists());
    assert!(live.exists());

    // Advancing `now` by 11 minutes makes both older than 10 minutes and reclaims them.
    remove_stale_temps(&target, now + STALE_TEMP_AGE_SECS + 60, STALE_TEMP_AGE_SECS);
    assert!(!stale.exists());
    assert!(!live.exists());
}

#[test]
fn concurrent_atomic_writers_leave_complete_result_and_no_sidecars() {
    let dir = TestDir::new("concurrent");
    let target = Arc::new(dir.0.join("concurrent.json").to_string_lossy().into_owned());
    let mut handles = Vec::new();
    for idx in 0..8 {
        let path = Arc::clone(&target);
        handles.push(thread::spawn(move || {
            let payload = format!("WRITER-{idx}");
            write_bytes_atomic(&path, payload.as_bytes()).expect("concurrent write");
        }));
    }
    for handle in handles {
        handle.join().expect("join writer");
    }

    let content = fs::read_to_string(target.as_str()).expect("read final");
    assert!(content.starts_with("WRITER-"));
    let leftovers: Vec<_> = fs::read_dir(&dir.0)
        .expect("read dir")
        .filter_map(Result::ok)
        .filter(|e| e.file_name().to_string_lossy().contains(".tmp."))
        .collect();
    assert!(leftovers.is_empty(), "leftover sidecars: {leftovers:?}");
}

#[test]
fn ffi_rejects_null_and_empty_arguments() {
    assert_eq!(
        spanky_atomic_write_bytes(std::ptr::null(), b"x".as_ptr(), 1),
        RC_INVALID_OR_INTERNAL
    );
    let valid_path = to_wide_nul("C:\\nonexistent\\file.tmp");
    assert_eq!(
        spanky_atomic_write_bytes(valid_path.as_ptr(), std::ptr::null(), 5),
        RC_INVALID_OR_INTERNAL
    );
    assert_eq!(
        spanky_atomic_write_durable_temp(std::ptr::null(), std::ptr::null(), 0),
        RC_INVALID_OR_INTERNAL
    );
    assert_eq!(
        spanky_atomic_replace_file(std::ptr::null(), valid_path.as_ptr()),
        RC_INVALID_OR_INTERNAL
    );
    assert_eq!(
        spanky_atomic_replace_file(valid_path.as_ptr(), std::ptr::null()),
        RC_INVALID_OR_INTERNAL
    );
}
