use super::*;
use super::part1::*;

#[test]
pub(super) fn folder_source_and_task_delete_guards() {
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
pub(super) fn ffi_entry_points_validate_and_roundtrip() {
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

#[test]
pub(super) fn elevation_depends_on_the_location_a_delete_targets() {
    let common = r"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\StartUp";
    let user = r"C:\Users\Test\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup";

    // A registry delete needs elevation for the machine hive only.
    assert_eq!(
        requires_elevation("Registry", HIVE_CURRENT_USER, RUN_PATH, common, true),
        Some(false)
    );
    assert_eq!(
        requires_elevation("Registry", HIVE_LOCAL_MACHINE, RUN_PATH, common, true),
        Some(true)
    );

    // A folder delete follows the folder it sits in, ignoring case.
    assert_eq!(
        requires_elevation(
            "StartupFolder",
            HIVE_CURRENT_USER,
            &common.to_uppercase(),
            common,
            true
        ),
        Some(true)
    );
    assert_eq!(
        requires_elevation("StartupFolder", HIVE_CURRENT_USER, user, common, true),
        Some(false)
    );

    // A scheduled task is machine-wide whatever the hive says.
    assert_eq!(
        requires_elevation("ScheduledTask", HIVE_CURRENT_USER, "", common, true),
        Some(true)
    );

    // An unknown source kind is treated as user-scoped.
    assert_eq!(
        requires_elevation("SomethingElse", HIVE_LOCAL_MACHINE, "", common, true),
        Some(false)
    );
}

#[test]
pub(super) fn a_non_ascii_folder_path_defers_to_the_managed_resolver() {
    let common = r"C:\ProgramData\Startup";
    let non_ascii = r"C:\Users\Žluťoučký\Startup";

    assert_eq!(
        requires_elevation("StartupFolder", HIVE_CURRENT_USER, non_ascii, common, true),
        None
    );
    assert_eq!(
        requires_elevation("StartupFolder", HIVE_CURRENT_USER, common, non_ascii, true),
        None
    );
    // The same deferral applies to a toggle, not just a delete.
    assert_eq!(
        requires_elevation("StartupFolder", HIVE_CURRENT_USER, non_ascii, common, false),
        None
    );
}

#[test]
pub(super) fn a_toggle_outside_a_startup_folder_only_follows_the_hive() {
    let common = r"C:\ProgramData\Startup";

    // A machine hive needs elevation before the kind is even consulted.
    assert_eq!(
        requires_elevation("SomethingElse", HIVE_LOCAL_MACHINE, "", common, false),
        Some(true)
    );
    // A user hive toggle of a registry entry never does.
    assert_eq!(
        requires_elevation("Registry", HIVE_CURRENT_USER, RUN_PATH, common, false),
        Some(false)
    );
    // An unknown kind is not a folder, so it stays user-scoped too.
    assert_eq!(
        requires_elevation("SomethingElse", HIVE_CURRENT_USER, "", common, false),
        Some(false)
    );
}
