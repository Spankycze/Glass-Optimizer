use super::delta::{compute_delta, should_persist_delta_baseline, StartupDeltaNative};
use super::exports::{
    spanky_startup_check_target_vacancy, spanky_startup_classify_source_kind,
    spanky_startup_compute_delta, spanky_startup_is_legacy_desktop_ini,
    spanky_startup_matches_expected_command, spanky_startup_may_delete_rollback_target,
    spanky_startup_may_recreate_source_rollback, spanky_startup_should_persist_delta_baseline,
};
use super::rules::{
    classify_source_kind, is_admissible_registry_move, is_legacy_desktop_ini,
    is_movable_reg_value_kind, is_protected_task_delete_path, requires_elevation,
    validate_folder_source, DELTA_BASELINE_REFRESH_TICKS, HIVE_CURRENT_USER, HIVE_LOCAL_MACHINE,
    REG_KIND_EXPAND_STRING, REG_KIND_STRING, RUN_ONCE_PATH, RUN_PATH, SOURCE_KIND_REGISTRY,
    SOURCE_KIND_SCHEDULED_TASK, SOURCE_KIND_STARTUP_FOLDER, SOURCE_KIND_UNKNOWN, VIEW_REGISTRY_32,
    VIEW_REGISTRY_64,
};

fn to_wide(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

fn encode_rows(rows: &[(bool, &str, &str, Option<&str>)]) -> Vec<u8> {
    let mut out = Vec::new();
    out.extend_from_slice(&(rows.len() as u32).to_le_bytes());
    for &(enabled, id, cmd, path) in rows {
        out.push(u8::from(enabled));
        out.extend_from_slice(&(id.len() as u32).to_le_bytes());
        out.extend_from_slice(id.as_bytes());
        out.extend_from_slice(&(cmd.len() as u32).to_le_bytes());
        out.extend_from_slice(cmd.as_bytes());
        match path {
            None => out.extend_from_slice(&u32::MAX.to_le_bytes()),
            Some(p) => {
                out.extend_from_slice(&(p.len() as u32).to_le_bytes());
                out.extend_from_slice(p.as_bytes());
            }
        }
    }
    out
}

#[test]
fn source_kind_and_desktop_ini_classification() {
    assert_eq!(classify_source_kind("Registry"), SOURCE_KIND_REGISTRY);
    assert_eq!(
        classify_source_kind("startupfolder"),
        SOURCE_KIND_STARTUP_FOLDER
    );
    assert_eq!(
        classify_source_kind("SCHEDULEDTASK"),
        SOURCE_KIND_SCHEDULED_TASK
    );
    assert_eq!(classify_source_kind("Other"), SOURCE_KIND_UNKNOWN);

    assert!(is_legacy_desktop_ini(
        "StartupFolder",
        r"C:\Users\Test\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup\desktop.ini"
    ));
    assert!(is_legacy_desktop_ini("startupfolder", "DESKTOP.INI"));
    assert!(!is_legacy_desktop_ini("Registry", "desktop.ini"));
    assert!(!is_legacy_desktop_ini(
        "StartupFolder",
        r"C:\Startup\app.lnk"
    ));
}

#[test]
fn delta_baseline_persistence_rules() {
    let base: i64 = 638_000_000_000_000_000;
    let two_min: i64 = 2 * 60 * 10_000_000;
    assert!(!should_persist_delta_baseline(
        true,
        3,
        3,
        base,
        base + two_min,
        true
    ));
    assert!(should_persist_delta_baseline(
        false,
        0,
        3,
        base,
        base + two_min,
        true
    ));
    assert!(should_persist_delta_baseline(
        true,
        2,
        3,
        base,
        base + two_min,
        true
    ));
    assert!(should_persist_delta_baseline(
        true,
        3,
        3,
        0,
        base + two_min,
        true
    ));
    assert!(should_persist_delta_baseline(
        true,
        3,
        3,
        base,
        base - 1,
        true
    ));
    assert!(should_persist_delta_baseline(true, 3, 3, base, base, true));
    assert!(should_persist_delta_baseline(
        true,
        3,
        3,
        base,
        base + DELTA_BASELINE_REFRESH_TICKS,
        true
    ));
    assert!(should_persist_delta_baseline(
        true,
        3,
        3,
        base,
        base + two_min,
        false
    ));
}

#[test]
fn delta_computation_matches_managed_semantics() {
    let prev = encode_rows(&[
        (true, "A", "a.exe", None),
        (true, "B", "b.exe", None),
        (false, "C", "c.exe", None),
    ]);
    let curr = encode_rows(&[
        (true, "a", "a2.exe", None),
        (false, "C", "c.exe", None),
        (true, "D", "d.exe", None),
    ]);
    let delta = compute_delta(&prev, &curr).expect("ASCII delta");
    assert_eq!(
        delta,
        StartupDeltaNative {
            added: 1,
            removed: 1,
            changed: 1
        }
    );

    // Duplicate IDs ignored without skewing counts
    let dup_prev = encode_rows(&[
        (true, "A", "a.exe", None),
        (true, "a", "a-dup.exe", None),
        (true, "B", "b.exe", None),
    ]);
    let dup_curr = encode_rows(&[
        (true, "B", "b.exe", None),
        (true, "b", "b-dup.exe", None),
        (false, "A", "a.exe", None),
    ]);
    let dup_delta = compute_delta(&dup_prev, &dup_curr).expect("dup delta");
    assert_eq!(
        dup_delta,
        StartupDeltaNative {
            added: 0,
            removed: 0,
            changed: 1
        }
    );

    // Path case-only change is NOT a delta change
    let path_prev = encode_rows(&[(true, "p1", "tool.exe", Some(r"C:\Apps\Tool.exe"))]);
    let path_curr = encode_rows(&[(true, "p1", "tool.exe", Some(r"c:\apps\TOOL.EXE"))]);
    assert_eq!(
        compute_delta(&path_prev, &path_curr),
        Some(StartupDeltaNative {
            added: 0,
            removed: 0,
            changed: 0
        })
    );

    // None vs Some("") IS a change
    let null_prev = encode_rows(&[(true, "p1", "tool.exe", None)]);
    let empty_curr = encode_rows(&[(true, "p1", "tool.exe", Some(""))]);
    assert_eq!(
        compute_delta(&null_prev, &empty_curr),
        Some(StartupDeltaNative {
            added: 0,
            removed: 0,
            changed: 1
        })
    );

    // Non-ASCII ID abstains for C# fallback
    let non_ascii = encode_rows(&[(true, "Příliš", "a.exe", None)]);
    assert_eq!(compute_delta(&non_ascii, &non_ascii), None);
}

#[test]
fn registry_admissibility_and_elevation_rules() {
    assert!(is_admissible_registry_move(
        "Registry",
        true,
        "Spotify",
        "\"C:\\Apps\\Spotify.exe\" --silent",
        HIVE_CURRENT_USER,
        VIEW_REGISTRY_64,
        RUN_PATH
    ));
    assert!(is_admissible_registry_move(
        "registry",
        true,
        "Updater",
        "app.exe",
        HIVE_LOCAL_MACHINE,
        VIEW_REGISTRY_32,
        RUN_ONCE_PATH
    ));
    assert!(!is_admissible_registry_move(
        "Registry",
        false,
        "Spotify",
        "app.exe",
        HIVE_CURRENT_USER,
        VIEW_REGISTRY_64,
        RUN_PATH
    ));
    assert!(!is_admissible_registry_move(
        "Registry",
        true,
        " ",
        "app.exe",
        HIVE_CURRENT_USER,
        VIEW_REGISTRY_64,
        RUN_PATH
    ));
    assert!(!is_admissible_registry_move(
        "Registry",
        true,
        "Spotify",
        "app.exe",
        HIVE_CURRENT_USER,
        VIEW_REGISTRY_64,
        "Software\\Microsoft\\Windows\\CurrentVersion\\Run\\SpankyhoDisabled"
    ));
    assert!(!is_admissible_registry_move(
        "ScheduledTask",
        true,
        "Spotify",
        "app.exe",
        HIVE_CURRENT_USER,
        VIEW_REGISTRY_64,
        RUN_PATH
    ));

    assert!(is_movable_reg_value_kind(REG_KIND_STRING));
    assert!(is_movable_reg_value_kind(REG_KIND_EXPAND_STRING));
    assert!(!is_movable_reg_value_kind(4));
    assert!(!is_movable_reg_value_kind(7));

    let common = r"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Startup";
    let user = r"C:\Users\Test\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup";
    assert_eq!(
        requires_elevation("Registry", HIVE_CURRENT_USER, RUN_PATH, common, false),
        Some(false)
    );
    assert_eq!(
        requires_elevation("Registry", HIVE_LOCAL_MACHINE, RUN_PATH, common, false),
        Some(true)
    );
    assert_eq!(
        requires_elevation("StartupFolder", HIVE_CURRENT_USER, common, common, false),
        Some(true)
    );
    assert_eq!(
        requires_elevation("StartupFolder", HIVE_CURRENT_USER, user, common, true),
        Some(false)
    );
    assert_eq!(
        requires_elevation("ScheduledTask", HIVE_CURRENT_USER, "", common, true),
        Some(true)
    );
}

#[test]
fn folder_source_and_task_delete_guards() {
    let user = r"C:\Users\Test\Startup";
    let common = r"C:\ProgramData\Startup";
    assert_eq!(
        validate_folder_source(r"C:\Users\Test\Startup\app.lnk", user, user, common, true),
        Some(true)
    );
    assert_eq!(
        validate_folder_source(
            r"C:\Users\Test\Startup\SpankyhoDisabled\app.lnk",
            user,
            user,
            common,
            false
        ),
        Some(true)
    );
    assert_eq!(
        validate_folder_source(r"C:\Users\Test\Startup\app.lnk", user, user, common, false),
        Some(false)
    );
    assert_eq!(
        validate_folder_source(
            r"C:\Users\Test\Startup\Sub\app.lnk",
            user,
            user,
            common,
            true
        ),
        Some(false)
    );
    assert_eq!(
        validate_folder_source(
            r"C:\Users\Test\Startup\desktop.ini",
            user,
            user,
            common,
            true
        ),
        Some(false)
    );
    assert_eq!(
        validate_folder_source(r"fixture.lnk", user, user, common, true),
        Some(false)
    );
    assert_eq!(
        validate_folder_source(
            r"C:\Users\Test\Startup\..\Startup\app.lnk",
            user,
            user,
            common,
            true
        ),
        None
    );

    assert!(is_protected_task_delete_path(
        r"\Microsoft\Windows\Defrag\ScheduledDefrag"
    ));
    assert!(is_protected_task_delete_path(r"\spankyhooptimizer-Boot"));
    assert!(!is_protected_task_delete_path(r"\ThirdParty\Updater"));
}

#[test]
fn ffi_entry_points_validate_and_roundtrip() {
    unsafe {
        let reg = to_wide("Registry");
        let folder = to_wide("StartupFolder");
        let desktop = to_wide(r"C:\Startup\desktop.ini");
        assert_eq!(spanky_startup_classify_source_kind(reg.as_ptr()), 1);
        assert_eq!(spanky_startup_classify_source_kind(std::ptr::null()), 0);
        assert_eq!(
            spanky_startup_is_legacy_desktop_ini(folder.as_ptr(), desktop.as_ptr()),
            1
        );

        assert_eq!(
            spanky_startup_should_persist_delta_baseline(2, 0, 0, 0, 0, 1),
            -1
        );
        assert_eq!(
            spanky_startup_should_persist_delta_baseline(1, 3, 3, 100, 200, 1),
            0
        );

        let prev = encode_rows(&[(true, "One", "one.exe", None)]);
        let curr = encode_rows(&[(true, "Two", "two.exe", None)]);
        let mut out = StartupDeltaNative::default();
        assert_eq!(
            spanky_startup_compute_delta(
                prev.as_ptr(),
                prev.len(),
                curr.as_ptr(),
                curr.len(),
                &mut out
            ),
            1
        );
        assert_eq!(
            out,
            StartupDeltaNative {
                added: 1,
                removed: 1,
                changed: 0
            }
        );
        assert_eq!(
            spanky_startup_compute_delta(
                prev.as_ptr(),
                prev.len(),
                curr.as_ptr(),
                curr.len(),
                std::ptr::null_mut()
            ),
            -1
        );

        let cmd_a = to_wide("app.exe --silent");
        let cmd_b = to_wide("APP.exe --silent");
        assert_eq!(
            spanky_startup_matches_expected_command(1, cmd_a.as_ptr(), cmd_a.as_ptr()),
            1
        );
        assert_eq!(
            spanky_startup_matches_expected_command(1, cmd_b.as_ptr(), cmd_a.as_ptr()),
            0
        );
        assert_eq!(
            spanky_startup_matches_expected_command(0, std::ptr::null(), cmd_a.as_ptr()),
            0
        );

        assert_eq!(spanky_startup_may_recreate_source_rollback(1, 0), 1);
        assert_eq!(spanky_startup_may_recreate_source_rollback(1, 1), 0);
        assert_eq!(spanky_startup_may_recreate_source_rollback(0, 0), 0);
        assert_eq!(spanky_startup_may_recreate_source_rollback(2, 0), -1);

        assert_eq!(
            spanky_startup_may_delete_rollback_target(
                1,
                1,
                1,
                cmd_a.as_ptr(),
                REG_KIND_STRING,
                cmd_a.as_ptr(),
                REG_KIND_STRING
            ),
            1
        );
        assert_eq!(
            spanky_startup_may_delete_rollback_target(
                1,
                1,
                1,
                cmd_a.as_ptr(),
                REG_KIND_EXPAND_STRING,
                cmd_a.as_ptr(),
                REG_KIND_STRING
            ),
            0
        );

        let names = b"Spotify\0Notion";
        let entry = to_wide("SPOTIFY");
        let other = to_wide("Discord");
        assert_eq!(
            spanky_startup_check_target_vacancy(names.as_ptr(), names.len(), entry.as_ptr(), 0),
            1
        );
        assert_eq!(
            spanky_startup_check_target_vacancy(names.as_ptr(), names.len(), other.as_ptr(), 1),
            2
        );
        assert_eq!(
            spanky_startup_check_target_vacancy(names.as_ptr(), names.len(), other.as_ptr(), 0),
            0
        );
    }
}
