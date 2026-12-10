use super::part2::*;

use super::*;

fn units(text: &str) -> Vec<u16> {
    text.encode_utf16().collect()
}

fn restore(name: &str, kind: i32, value: &str) -> Option<bool> {
    should_restore(&units(name), kind, Some(&units(value)))
}

#[test]
fn shutdown_overrides_restore_any_string() {
    assert_eq!(restore("AutoEndTasks", KIND_STRING, "1"), Some(true));
    assert_eq!(restore("AutoEndTasks", KIND_STRING, "0"), Some(true));
    assert_eq!(
        should_restore(&units("AutoEndTasks"), KIND_STRING, None),
        Some(false)
    );
    assert_eq!(restore("HungAppTimeout", KIND_STRING, "10000"), Some(true));
}

#[test]
fn an_absent_value_or_kind_is_healthy() {
    assert_eq!(
        should_restore(&units("AutoEndTasks"), -1, None),
        Some(false)
    );
    assert_eq!(
        should_restore(&units("TdrDelay"), KIND_DWORD, None),
        Some(false)
    );
    assert_eq!(restore("SvcHostSplitThresholdInKB", -1, ""), Some(false));
}

#[test]
fn an_unexpected_kind_is_never_restored() {
    assert_eq!(restore("AutoEndTasks", KIND_DWORD, "1"), Some(false));
    assert_eq!(restore("HungAppTimeout", 3, "2000"), Some(false));
    assert_eq!(restore("TdrDelay", KIND_STRING, "10"), Some(false));
    assert_eq!(
        restore("GameDVR_FSEBehaviorMode", KIND_STRING, "2"),
        Some(false)
    );
}

#[test]
fn service_timeout_only_differs_from_the_windows_default() {
    assert_eq!(
        restore("WaitToKillServiceTimeout", KIND_STRING, "2000"),
        Some(true)
    );
    assert_eq!(
        restore("WaitToKillServiceTimeout", KIND_STRING, "5000"),
        Some(false)
    );
    assert_eq!(
        restore("WaitToKillServiceTimeout", KIND_STRING, "abc"),
        Some(true)
    );
}

#[test]
fn gpu_and_mmcss_defaults_are_exact_numbers() {
    assert_eq!(restore("GPU Priority", KIND_DWORD, "8"), Some(false));
    assert_eq!(restore("GPU Priority", KIND_DWORD, "16"), Some(true));
    assert_eq!(
        restore("SystemResponsiveness", KIND_DWORD, "20"),
        Some(false)
    );
    assert_eq!(
        restore("SystemResponsiveness", KIND_DWORD, "10"),
        Some(true)
    );
    assert_eq!(
        restore("DisablePagingExecutive", KIND_DWORD, "0"),
        Some(false)
    );
    assert_eq!(
        restore("DisablePagingExecutive", KIND_DWORD, "1"),
        Some(true)
    );
    assert_eq!(restore("LargeSystemCache", KIND_DWORD, "1"), Some(true));
    assert_eq!(restore("TdrDelay", KIND_DWORD, "10"), Some(true));
}

#[test]
fn only_the_confirmed_service_grouping_tweak_is_reverted() {
    assert_eq!(
        restore("SvcHostSplitThresholdInKB", KIND_DWORD, "-1"),
        Some(true)
    );
    assert_eq!(
        restore("SvcHostSplitThresholdInKB", KIND_DWORD, "3670016"),
        Some(false)
    );
    assert_eq!(
        restore("SvcHostSplitThresholdInKB", KIND_DWORD, "4294967295"),
        None
    );
}

#[test]
fn fullscreen_bad_value_compares_after_trimming() {
    assert_eq!(
        restore("GameDVR_FSEBehaviorMode", KIND_DWORD, "2"),
        Some(true)
    );
    assert_eq!(
        restore("GameDVR_FSEBehaviorMode", KIND_DWORD, "0"),
        Some(false)
    );
}

#[test]
fn an_unknown_rule_or_unparsable_number_is_no_verdict() {
    assert_eq!(restore("NetworkThrottlingIndex", KIND_DWORD, "10"), None);
    assert_eq!(restore("", KIND_DWORD, "8"), None);
    assert_eq!(restore("GPU Priority", KIND_DWORD, " 8"), None);
    assert_eq!(restore("GPU Priority", KIND_DWORD, "+8"), None);
    assert_eq!(restore("GPU Priority", KIND_DWORD, "08"), None);
    assert_eq!(restore("GPU Priority", KIND_DWORD, "2147483648"), None);
}

#[test]
fn the_expected_kind_follows_the_group() {
    assert_eq!(expected_kind(&units("AutoEndTasks")), Some(KIND_STRING));
    assert_eq!(
        expected_kind(&units("WaitToKillServiceTimeout")),
        Some(KIND_STRING)
    );
    assert_eq!(expected_kind(&units("TdrDelay")), Some(KIND_DWORD));
    assert_eq!(
        expected_kind(&units("SystemResponsiveness")),
        Some(KIND_DWORD)
    );
    assert_eq!(expected_kind(&units("HwSchMode")), None);
}

#[test]
fn deletes_and_writes_split_as_managed() {
    assert_eq!(restores_by_removing(&units("AutoEndTasks")), Some(true));
    assert_eq!(restores_by_removing(&units("TdrDelay")), Some(true));
    assert_eq!(
        restores_by_removing(&units("GameDVR_FSEBehaviorMode")),
        Some(true)
    );
    assert_eq!(
        restores_by_removing(&units("SvcHostSplitThresholdInKB")),
        Some(true)
    );
    assert_eq!(
        restores_by_removing(&units("LargeSystemCache")),
        Some(false)
    );
    assert_eq!(
        restores_by_removing(&units("DisablePagingExecutive")),
        Some(false)
    );
    assert_eq!(restores_by_removing(&units("GPU Priority")), Some(false));
    assert_eq!(
        restores_by_removing(&units("SystemResponsiveness")),
        Some(false)
    );
    assert_eq!(restores_by_removing(&units("unknown")), None);
}

#[test]
fn machine_groups_need_an_administrator() {
    for elevated in [
        "service-shutdown",
        "gpu-tdr",
        "gpu-priority",
        "memory-defaults",
        "mmcss-defaults",
    ] {
        assert_eq!(needs_administrator(&units(elevated)), Some(true));
    }
    assert_eq!(needs_administrator(&units("app-shutdown")), Some(false));
    assert_eq!(needs_administrator(&units("fullscreen")), Some(false));
    assert_eq!(needs_administrator(&units("green-ethernet")), Some(false));
    assert_eq!(needs_administrator(&units("unknown-group")), None);
}

#[test]
fn the_threshold_tail_still_uses_the_managed_parser() {
    // Every rule carrying `bad_at_most` is an app-shutdown rule, which
    // answers before the tail is reached, so prove the parser itself.
    assert_eq!(integer_text(&units("2000")), Some(2000));
    assert_eq!(integer_text(&units("+7")), Some(7));
    assert_eq!(integer_text(&units("0012")), Some(12));
    assert_eq!(integer_text(&units("-1")), Some(-1));
    assert_eq!(integer_text(&units("2147483648")), None);
    assert_eq!(integer_text(&units("")), None);
    assert_eq!(integer_text(&units("2000 ")), None);
}
