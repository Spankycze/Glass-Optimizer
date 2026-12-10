use super::*;

pub(super) fn to_wide(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

pub(super) fn encode_rows(rows: &[(bool, &str, &str, Option<&str>)]) -> Vec<u8> {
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
pub(super) fn source_kind_and_desktop_ini_classification() {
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
pub(super) fn delta_baseline_persistence_rules() {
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
pub(super) fn delta_computation_matches_managed_semantics() {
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
pub(super) fn registry_admissibility_and_elevation_rules() {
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
