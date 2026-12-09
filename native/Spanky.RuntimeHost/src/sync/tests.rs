use super::*;
use crate::cancel::CancellationToken;
use std::sync::atomic::{AtomicU32, Ordering};

fn unique_name(tag: &str) -> String {
    static COUNTER: AtomicU32 = AtomicU32::new(0);
    format!(
        "SpankyRuntimeHostTest-{}-{}-{tag}",
        std::process::id(),
        COUNTER.fetch_add(1, Ordering::Relaxed)
    )
}

#[test]
fn a_named_mutex_is_exclusive_across_threads() {
    let name = unique_name("exclusive");
    let guard = acquire_named_mutex(&name, 0).unwrap().expect("first owner");
    let blocked = std::thread::spawn({
        let name = name.clone();
        move || acquire_named_mutex(&name, 0).map(|guard| guard.is_some())
    });
    assert!(!blocked.join().unwrap().unwrap());
    guard.release().unwrap();
    let next =
        std::thread::spawn(move || acquire_named_mutex(&name, 500).map(|guard| guard.is_some()));
    assert!(next.join().unwrap().unwrap());
}

#[test]
fn dropping_the_guard_releases_the_mutex() {
    let name = unique_name("drop");
    drop(acquire_named_mutex(&name, 0).unwrap().expect("owner"));
    let next =
        std::thread::spawn(move || acquire_named_mutex(&name, 500).map(|guard| guard.is_some()));
    assert!(next.join().unwrap().unwrap());
}

#[test]
fn a_world_mutex_can_be_taken_released_and_retaken() {
    let name = unique_name("world");
    let guard = acquire_named_mutex_world(&name, 0)
        .unwrap()
        .expect("world owner");
    guard.release().unwrap();
    let again = acquire_named_mutex_world(&name, 0).unwrap();
    assert!(again.is_some());
    drop(again);
}

#[test]
fn a_cancelled_waiter_gives_up_without_the_mutex() {
    let name = unique_name("cancel");
    let guard = acquire_named_mutex(&name, 0).unwrap().expect("owner");
    let token = CancellationToken::new();
    let waiter = std::thread::spawn({
        let name = name.clone();
        let token = token.clone();
        move || acquire_named_mutex_cancellable(&name, 1_000, &token).map(|guard| guard.is_some())
    });
    std::thread::sleep(Duration::from_millis(30));
    assert!(token.cancel());
    assert!(!waiter.join().unwrap().unwrap());
    guard.release().unwrap();
}

#[test]
fn a_cancelled_path_lock_returns_none() {
    let directory = std::env::temp_dir().join(unique_name("cancelled"));
    let ownership = directory.join("ownership.json");
    let token = CancellationToken::new();
    assert!(token.cancel());
    assert!(acquire_path_file_lock(&ownership, &token)
        .unwrap()
        .is_none());
    let _ = fs::remove_dir_all(&directory);
}

#[test]
fn a_path_lock_sits_next_to_the_ownership_file_and_frees_on_drop() {
    let directory = std::env::temp_dir().join(unique_name("path"));
    let ownership = directory.join("ownership.json");
    let token = CancellationToken::new();
    let guard = acquire_path_file_lock(&ownership, &token)
        .unwrap()
        .expect("path owner");
    assert!(directory.join("ownership.json.lock").exists());
    drop(guard);
    // A released lock is immediately available again.
    let again = acquire_path_file_lock(&ownership, &token).unwrap();
    assert!(again.is_some());
    drop(again);
    let _ = fs::remove_dir_all(&directory);
}
