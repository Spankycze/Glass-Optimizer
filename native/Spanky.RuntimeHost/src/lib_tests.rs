//! Coverage for the modules the recent `lib.rs` edits registered:
//! `win32_error` plus the `ai_system_catalog` / `ai_system_policy` split.

use std::io;
use std::path::Path;
use std::time::{Duration, Instant};

use windows::core::{Error as WinError, HRESULT};

use crate::ai_system_catalog::{
    CRITICAL_SERVICES, DRIVER_ALLOWLIST, SERVICE_ALLOWLIST, TASK_ALLOWLIST,
};
use crate::ai_system_policy::{
    is_journal_conflict, is_passive_observation, is_structural_block_reason,
    normalize_system_image_path, round_load_tenth, service_start_allows_restore,
    unsupported_config_error, SafeWindowGate, CLOUD_DISABLED, JOURNAL_CONFLICT_CHANGED,
    JOURNAL_CONFLICT_CREATED, SEARCH_DISABLED,
};
use crate::ai_system_types::{AiSystemRuntimeConfig, AiSystemRuntimeItemState};
use crate::win32_error::{io_error, win32_code};

fn hresult(code: u32) -> WinError {
    WinError::from_hresult(HRESULT(code as i32))
}

#[test]
fn an_hresult_only_loses_its_win32_facility() {
    assert_eq!(win32_code(0x8007_0005u32 as i32), 5);
    assert_eq!(win32_code(0x8007_0432u32 as i32), 1074);
    assert_eq!(win32_code(0), 0);
    // Genuine COM statuses carry no Win32 facility and must survive untouched.
    assert_eq!(win32_code(0x8000_4005u32 as i32), 0x8000_4005u32 as i32);
    assert_eq!(win32_code(0x8004_0154u32 as i32), 0x8004_0154u32 as i32);
}

/// The regression behind `win32_error`: handing `0x80070005` straight to
/// `from_raw_os_error` made every `kind()` check fall back to `Uncategorized`,
/// so retry and tolerance branches stopped matching.
#[test]
fn wrapped_win32_codes_keep_their_error_kind() {
    assert_eq!(
        io_error(hresult(0x8007_0005)).kind(),
        io::ErrorKind::PermissionDenied
    );
    assert_eq!(
        io_error(hresult(0x8007_0002)).kind(),
        io::ErrorKind::NotFound
    );
    // A COM status stays a COM status: nothing is unpacked from it.
    assert_eq!(
        io_error(hresult(0x8000_4005)).raw_os_error(),
        Some(0x8000_4005u32 as i32)
    );
}

#[test]
fn a_quiet_window_needs_two_votes_before_new_discovery() {
    let mut gate = SafeWindowGate::default();
    let now = Instant::now();
    let first = gate.evaluate_at(true, true, 17.0, false, true, now);
    assert!(first.allow_managed_continue);
    assert!(!first.allow_new_discovery, "jeden vzorek ještě není klid");
    let second = gate.evaluate_at(true, true, 17.0, false, true, now);
    assert!(second.allow_managed_continue);
    assert!(second.allow_new_discovery);
}

#[test]
fn a_game_puts_discovery_on_hold_and_a_busy_cpu_closes_the_window() {
    let mut gate = SafeWindowGate::default();
    let end = Instant::now();

    let playing = gate.evaluate_at(true, true, 8.0, true, true, end);
    assert!(!playing.allow_managed_continue);
    assert!(!playing.allow_new_discovery);

    // Quiet, but the player just left the game: continue, do not discover.
    for _ in 0..2 {
        let verdict = gate.evaluate_at(true, true, 8.0, false, true, end);
        assert!(verdict.allow_managed_continue);
        assert!(!verdict.allow_new_discovery, "post-game hold drží");
    }
    let after_hold = end + Duration::from_secs(46);
    let verdict = gate.evaluate_at(true, true, 8.0, false, true, after_hold);
    assert!(verdict.allow_new_discovery);

    // Hysteresis band keeps a running experiment alive ...
    let band = gate.evaluate_at(true, true, 20.0, false, true, after_hold);
    assert!(band.allow_managed_continue);
    assert!(!band.allow_new_discovery);
    // ... until two high-load votes, while truly hard load stops it at once.
    let vote = gate.evaluate_at(true, true, 30.0, false, true, after_hold);
    assert!(vote.allow_managed_continue, "první hlas ještě nekončí");
    let exit = gate.evaluate_at(true, true, 30.0, false, true, after_hold);
    assert!(!exit.allow_managed_continue);
    let hard = gate.evaluate_at(true, true, 40.0, false, true, after_hold);
    assert!(!hard.allow_managed_continue);
    assert!(!hard.allow_new_discovery);
}

#[test]
fn a_disabled_or_implausible_window_never_opens() {
    let now = Instant::now();
    for (enabled, self_optimization, load) in [
        (false, true, 5.0),
        (true, false, 5.0),
        (true, true, f64::NAN),
        (true, true, -1.0),
        (true, true, 101.0),
    ] {
        let mut gate = SafeWindowGate::default();
        for _ in 0..3 {
            let verdict = gate.evaluate_at(enabled, self_optimization, load, false, true, now);
            assert!(!verdict.allow_managed_continue, "{load}");
            assert!(!verdict.allow_new_discovery, "{load}");
        }
    }
}

#[test]
fn structural_block_reasons_match_regardless_of_case() {
    assert!(is_structural_block_reason("OS ERROR 2"));
    assert!(is_structural_block_reason(
        "služba není v automatic/demand stavu"
    ));
    assert!(is_structural_block_reason("Task není povolený"));
    assert!(is_structural_block_reason(
        "Cannot find the file specified."
    ));
    assert!(!is_structural_block_reason("CPU load is too high"));
    assert!(!is_structural_block_reason(""));
}

#[test]
fn cloud_and_search_requests_fail_closed() {
    let mut config = AiSystemRuntimeConfig {
        cloud_sync_enabled: false,
        disable_windows_search_indexing: false,
        ..AiSystemRuntimeConfig::default()
    };
    assert_eq!(unsupported_config_error(&config), "");
    config.disable_windows_search_indexing = true;
    assert_eq!(unsupported_config_error(&config), SEARCH_DISABLED);
    // Cloud sync is refused first, even when search is asked for as well.
    config.cloud_sync_enabled = true;
    assert_eq!(unsupported_config_error(&config), CLOUD_DISABLED);
}

#[test]
fn system_image_paths_are_rebased_on_the_windows_directory() {
    let windows = Path::new(r"D:\Windows");
    assert_eq!(
        normalize_system_image_path(r"\SystemRoot\System32\svchost.exe", windows),
        r"D:\Windows\System32\svchost.exe"
    );
    assert_eq!(
        normalize_system_image_path(r"system32\drivers\disk.sys", windows),
        r"D:\Windows\System32\drivers\disk.sys"
    );
    assert_eq!(
        normalize_system_image_path(r"C:\Tools\own.exe", windows),
        r"C:\Tools\own.exe"
    );
}

#[test]
fn restore_accepts_the_original_or_the_candidate_start() {
    assert!(service_start_allows_restore(4, 4, 3));
    assert!(service_start_allows_restore(3, 4, 3));
    assert!(!service_start_allows_restore(2, 4, 3));
    assert!(!service_start_allows_restore(0, 4, 3));
}

#[test]
fn only_read_only_inventory_counts_as_passive() {
    let passive = AiSystemRuntimeItemState {
        kind: "service".to_string(),
        last_action: "none".to_string(),
        blocked_reason: "Sledování [Spooler]".to_string(),
        feature_observation_samples: 3,
        ..AiSystemRuntimeItemState::default()
    };
    assert!(is_passive_observation(&passive));

    type Mutation = Box<dyn Fn(&mut AiSystemRuntimeItemState)>;
    let mutations: Vec<Mutation> = vec![
        Box::new(|item| item.managed = true),
        Box::new(|item| item.sleeping = true),
        Box::new(|item| item.rollbacks = 1),
        Box::new(|item| item.verification_samples = 1),
        Box::new(|item| item.kind = "task".to_string()),
        Box::new(|item| item.last_action = "sleep".to_string()),
        Box::new(|item| item.blocked_reason = "Denylist".to_string()),
        Box::new(|item| item.feature_observation_samples = 0),
    ];
    for mutate in mutations {
        let mut item = passive.clone();
        mutate(&mut item);
        assert!(!is_passive_observation(&item), "{item:?}");
    }
}

#[test]
fn journal_conflicts_are_only_the_two_own_sentinels() {
    for text in [JOURNAL_CONFLICT_CHANGED, JOURNAL_CONFLICT_CREATED] {
        assert!(is_journal_conflict(&io::Error::new(
            io::ErrorKind::InvalidData,
            text
        )));
        assert!(!is_journal_conflict(&io::Error::other(text)), "{text}");
    }
    assert!(!is_journal_conflict(&io::Error::new(
        io::ErrorKind::InvalidData,
        "jiná chyba"
    )));
    assert!(!is_journal_conflict(&io::Error::new(
        io::ErrorKind::NotFound,
        JOURNAL_CONFLICT_CHANGED
    )));
}

#[test]
fn load_rounds_to_a_tenth_without_leaving_the_scale() {
    assert_eq!(round_load_tenth(12.34), 12.3);
    assert_eq!(round_load_tenth(12.36), 12.4);
    // Halfway values round to even, matching the managed reporter.
    assert_eq!(round_load_tenth(12.25), 12.2);
    assert_eq!(round_load_tenth(12.75), 12.8);
    assert_eq!(round_load_tenth(-3.0), 0.0);
    assert_eq!(round_load_tenth(150.0), 100.0);
    assert_eq!(round_load_tenth(f64::NAN), 0.0);
    assert_eq!(round_load_tenth(f64::INFINITY), 0.0);
}

/// The AI may only ever touch what the allowlists name, and nothing there may
/// collide with a service or driver the system cannot live without.
#[test]
fn allowlists_are_unique_and_keep_clear_of_critical_services() {
    let critical: Vec<String> = CRITICAL_SERVICES
        .iter()
        .map(|name| name.to_ascii_lowercase())
        .collect();
    for list in [SERVICE_ALLOWLIST, DRIVER_ALLOWLIST] {
        let mut seen: Vec<String> = Vec::new();
        for entry in list {
            let lower = entry.to_ascii_lowercase();
            assert!(
                !critical.contains(&lower),
                "{entry} je kritická služba nebo driver"
            );
            assert!(!seen.contains(&lower), "{entry} je v allowlistu dvakrát");
            seen.push(lower);
        }
    }
    let mut tasks: Vec<&str> = TASK_ALLOWLIST.to_vec();
    let unique = tasks.len();
    tasks.sort_unstable();
    tasks.dedup();
    assert_eq!(tasks.len(), unique, "allowlist úloh obsahuje duplikát");
}
