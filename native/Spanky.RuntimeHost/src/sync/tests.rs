//! Coverage for the `sync` paths the recent commits touched: the journal file
//! lock that must keep waiting on a sharing violation, and the named mutexes
//! whose creation falls back to `SYNCHRONIZE` when the owner denies modify
//! rights (`ec28047`), including the world-readable variant.

use std::fs;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU32, Ordering};
use std::sync::mpsc;
use std::thread;
use std::time::Duration;

use windows::core::PCWSTR;
use windows::Win32::Foundation::CloseHandle;
use windows::Win32::Security::Authorization::ConvertStringSecurityDescriptorToSecurityDescriptorW;
use windows::Win32::Security::{PSECURITY_DESCRIPTOR, SECURITY_ATTRIBUTES};

use super::*;
use crate::cancel::CancellationToken;

static NEXT_ID: AtomicU32 = AtomicU32::new(0);

fn unique_suffix() -> String {
    format!(
        "{}-{}",
        std::process::id(),
        NEXT_ID.fetch_add(1, Ordering::Relaxed)
    )
}

fn mutex_name(label: &str) -> String {
    format!(
        r"Local\SpankyhoOptimizer.SyncTests.{label}.{}",
        unique_suffix()
    )
}

fn ownership_path(label: &str) -> PathBuf {
    let directory = std::env::temp_dir().join("spanky-sync-tests");
    fs::create_dir_all(&directory).expect("temp directory");
    directory.join(format!("{label}-{}.json", unique_suffix()))
}

fn lock_path(ownership_path: &Path) -> PathBuf {
    let mut raw = ownership_path.as_os_str().to_owned();
    raw.push(".lock");
    PathBuf::from(raw)
}

/// DACL, která druhé otevření pustí jen k čekání (`SYNCHRONIZE`), ne k modifikaci.
fn synchronize_only_attributes() -> (SECURITY_ATTRIBUTES, OwnedSecurityDescriptor) {
    let sddl: Vec<u16> = "D:(A;;0x00100001;;;WD)"
        .encode_utf16()
        .chain(std::iter::once(0))
        .collect();
    let mut descriptor = PSECURITY_DESCRIPTOR::default();
    // SAFETY: SDDL i výstupní ukazatel platí po celou dobu konverze.
    unsafe {
        ConvertStringSecurityDescriptorToSecurityDescriptorW(
            PCWSTR(sddl.as_ptr()),
            1,
            &mut descriptor,
            None,
        )
    }
    .expect("SDDL popisovač");
    let descriptor = OwnedSecurityDescriptor(descriptor);
    let attributes = SECURITY_ATTRIBUTES {
        nLength: std::mem::size_of::<SECURITY_ATTRIBUTES>() as u32,
        lpSecurityDescriptor: descriptor.0 .0,
        bInheritHandle: false.into(),
    };
    (attributes, descriptor)
}

/// `5bb5db6`: windows-rs hlásí obsazenou zámku jako `0x80070020`, takže
/// porovnání syrových čísel propadlo a 60sekundové čekání okamžitě selhalo.
#[test]
fn a_contended_journal_lock_waits_for_release_instead_of_failing() {
    let ownership = ownership_path("ownership");
    let cancellation = CancellationToken::new();
    let held = acquire_path_file_lock(&ownership, &cancellation)
        .expect("první zámek")
        .expect("zámek musí být volný");
    assert!(lock_path(&ownership).is_file(), "zámek chybí vedle deníku");

    let contender_path = ownership.clone();
    let contender_token = CancellationToken::new();
    let canceller = contender_token.clone();
    let contender = thread::spawn(move || {
        acquire_path_file_lock(&contender_path, &contender_token).map(|guard| guard.is_some())
    });
    // Soupeř nesmí selhat hned, jen čekat; zrušení ho ukončí.
    thread::sleep(Duration::from_millis(200));
    canceller.cancel();
    match contender.join().expect("soupeř") {
        Ok(false) => {}
        other => panic!("obsazená zámka musí skončit zrušením, ne chybou: {other:?}"),
    }

    drop(held);
    let acquired = acquire_path_file_lock(&ownership, &cancellation)
        .expect("uvolněný zámek")
        .expect("zámek musí jít získat po uvolnění");
    drop(acquired);
}

#[test]
fn a_cancelled_journal_lock_is_never_created() {
    let ownership = ownership_path("cancelled");
    let cancellation = CancellationToken::new();
    cancellation.cancel();

    assert!(acquire_path_file_lock(&ownership, &cancellation)
        .expect("zrušený zámek")
        .is_none());
    assert!(
        !lock_path(&ownership).exists(),
        "zrušené čekání nesmí založit zámek"
    );
}

#[test]
fn a_named_mutex_releases_to_the_next_acquire() {
    let name = mutex_name("release");
    let guard = acquire_named_mutex(&name, 5_000)
        .expect("vytvoření mutexu")
        .expect("mutex musí být volný");
    guard.release().expect("uvolnění mutexu");

    let again = acquire_named_mutex(&name, 5_000)
        .expect("druhé získání")
        .expect("mutex musí být volný");
    again.release().expect("uvolnění mutexu");
}

/// `ec28047`: `CreateMutexW` žádá `MUTEX_ALL_ACCESS`, takže mutex s upřenými
/// modifikačními právy odmítl i čekání, které potřebuje jen `SYNCHRONIZE`.
#[test]
fn a_restricted_mutex_opens_with_synchronize_when_creation_is_denied() {
    let name = mutex_name("restricted");
    let (attributes, _descriptor) = synchronize_only_attributes();
    let creator = create_or_open_mutex(&name, Some(&attributes)).expect("vytvoření s DACL");

    let guard = acquire_named_mutex(&name, 5_000)
        .expect("fallback na SYNCHRONIZE nesmí selhat")
        .expect("nevlastněný mutex musí být volný");
    guard.release().expect("uvolnění mutexu");

    // SAFETY: Handle vznikl v tomto testu a dosud nebyl zavřen.
    unsafe { CloseHandle(creator) }.expect("uzavření tvůrčího handle");
}

#[test]
fn a_world_mutex_lets_a_plain_acquire_through() {
    let name = mutex_name("world");
    let world = acquire_named_mutex_world(&name, 5_000)
        .expect("vytvoření world mutexu")
        .expect("world mutex musí být volný");
    world.release().expect("uvolnění world mutexu");

    // Deskriptor `D:(A;;GA;;;WD)` musí projít i běžným `CreateMutexW`.
    let plain = acquire_named_mutex(&name, 5_000)
        .expect("běžné získání world mutexu")
        .expect("world mutex musí být volný");
    plain.release().expect("uvolnění mutexu");
}

#[test]
fn a_held_mutex_times_out_and_opens_after_release() {
    let name = mutex_name("held");
    let holder_name = name.clone();
    let (acquired_tx, acquired_rx) = mpsc::channel();
    let (release_tx, release_rx) = mpsc::channel::<()>();
    let holder = thread::spawn(move || {
        let guard = acquire_named_mutex(&holder_name, 5_000)
            .expect("získání v držícím vlákně")
            .expect("mutex musí být volný");
        acquired_tx.send(()).expect("signál o získání");
        release_rx.recv().expect("signál k uvolnění");
        drop(guard);
    });
    acquired_rx
        .recv_timeout(Duration::from_secs(5))
        .expect("držící vlákno převzalo mutex");

    assert!(
        acquire_named_mutex(&name, 0)
            .expect("timeout není chyba")
            .is_none(),
        "obsazený mutex nesmí projít"
    );

    release_tx.send(()).expect("uvolnění držícího vlákna");
    holder.join().expect("držící vlákno");
    let guard = acquire_named_mutex(&name, 5_000)
        .expect("získání po uvolnění")
        .expect("mutex musí být volný");
    guard.release().expect("uvolnění mutexu");
}

#[test]
fn an_abandoned_mutex_is_taken_over() {
    let name = mutex_name("abandoned");
    let holder_name = name.clone();
    let (acquired_tx, acquired_rx) = mpsc::channel();
    let holder = thread::spawn(move || {
        let guard = acquire_named_mutex(&holder_name, 5_000)
            .expect("získání v držícím vlákně")
            .expect("mutex musí být volný");
        acquired_tx.send(()).expect("signál o získání");
        // Vlákno skončí jako vlastník bez uvolnění: mutex zůstane opuštěný.
        std::mem::forget(guard);
    });
    acquired_rx
        .recv_timeout(Duration::from_secs(5))
        .expect("držící vlákno převzalo mutex");
    holder.join().expect("držící vlákno");

    let guard = acquire_named_mutex(&name, 5_000)
        .expect("opuštěný mutex musí jít převzít")
        .expect("opuštěný mutex se přebírá, neodmítá");
    guard.release().expect("uvolnění mutexu");
}
