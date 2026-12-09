use super::*;

fn default_clean_input() -> RepairBadTweaksInput {
    RepairBadTweaksInput {
        game_dvr_fse_mode: -1,
        overlay_test_mode: 0,
        enable_overlay: 1,
        thumbnail_autorun: 0,
        thumbnail_wow_autorun: 0,
        disable_paging_executive: 0,
        system_responsiveness: 20,
        shipped_with_reserves: 1,
        no_auto_update: 0,
        ..RepairBadTweaksInput::default()
    }
}

#[test]
fn clean_defaults_produce_zero_flags() {
    let input = default_clean_input();
    assert_eq!(eval_bad_tweaks(&input), 0);
}

#[test]
fn bad_tweaks_flags_detect_all_legacy_overrides() {
    let mut input = default_clean_input();
    input.game_dvr_fse_mode = 2;
    input.overlay_test_mode = 5;
    input.has_tdr_delay = 1;
    input.thumbnail_autorun = 3;
    input.thumbnail_wow_autorun = 3;
    input.disable_paging_executive = 1;
    input.system_responsiveness = 10;
    input.auto_end_tasks_is_one = 1;
    input.has_hung_app_timeout = 1;
    input.hung_app_timeout = 1500;
    input.has_wait_to_kill_app_timeout = 1;
    input.wait_to_kill_app_timeout = 2000;
    input.has_wait_to_kill_service_timeout = 1;
    input.wait_to_kill_service_timeout = 2000;
    input.has_svchost_split_int = 1;
    input.svchost_split_raw = -1;
    input.svchost_split_int_value = 33_554_432;
    input.ram_kb = 33_554_432;
    input.shipped_with_reserves = 0;
    input.no_auto_update = 1;

    let expected = FLAG_GAME_DVR_FSE_OVERRIDE
        | FLAG_MPO_DISABLED_OVERRIDE
        | FLAG_TDR_DELAY_OVERRIDE
        | FLAG_THUMBNAIL_AUTORUN
        | FLAG_THUMBNAIL_WOW_AUTORUN
        | FLAG_DISABLE_PAGING_EXECUTIVE
        | FLAG_SYSTEM_RESPONSIVENESS_OVERRIDE
        | FLAG_AUTO_END_TASKS
        | FLAG_HUNG_APP_TIMEOUT_AGGRESSIVE
        | FLAG_WAIT_TO_KILL_APP_AGGRESSIVE
        | FLAG_WAIT_TO_KILL_SVC_OVERRIDE
        | FLAG_SVCHOST_SPLIT_UINT_MAX
        | FLAG_SVCHOST_SPLIT_RAM_SIZED
        | FLAG_RESERVED_STORAGE_DISABLED
        | FLAG_WU_NO_AUTO_UPDATE;
    assert_eq!(eval_bad_tweaks(&input), expected);
}

#[test]
fn critical_maintenance_task_matches_exact_defrag_and_update_assistant_prefix() {
    let u16s = |s: &str| -> Vec<u16> { s.encode_utf16().collect() };
    assert!(is_critical_maintenance_task(&u16s(
        r"\microsoft\windows\defrag\scheduleddefrag"
    )));
    assert!(is_critical_maintenance_task(&u16s(
        r"\Microsoft\Windows\UpdateAssistant\UpdateAssistant"
    )));
    assert!(!is_critical_maintenance_task(&u16s(
        r"\Microsoft\Windows\Defrag\Other"
    )));
    assert!(!is_critical_maintenance_task(&u16s("")));
}

#[test]
fn scan_status_classification_and_ffi_null_guards() {
    assert_eq!(spanky_repair_classify_scan_status(0, 0), SCAN_STATUS_CLEAN);
    assert_eq!(
        spanky_repair_classify_scan_status(2, 1),
        SCAN_STATUS_NEEDS_REPAIR
    );
    assert_eq!(
        spanky_repair_classify_scan_status(0, 1),
        SCAN_STATUS_UNKNOWN
    );
    assert_eq!(spanky_repair_classify_scan_status(-1, 0), -1);

    unsafe {
        assert_eq!(
            spanky_repair_eval_bad_tweaks_registry(std::ptr::null(), std::ptr::null_mut()),
            -1
        );
        assert_eq!(
            spanky_repair_is_critical_maintenance_task(std::ptr::null(), 5),
            -1
        );
    }
}

#[test]
fn the_override_table_names_every_flag_exactly_once() {
    let mut seen = Vec::new();
    for (flag, _) in OVERRIDES {
        assert!(flag.is_power_of_two(), "every flag is one bit: {flag:#x}");
        assert!(!seen.contains(&flag), "flag listed twice: {flag:#x}");
        seen.push(flag);
    }
    assert_eq!(seen.len(), 15);
}

#[test]
fn a_single_field_change_flags_only_its_own_bit() {
    type Setup = fn(&mut RepairBadTweaksInput);
    let cases: [(Setup, u32); 8] = [
        (
            |input| input.game_dvr_fse_mode = 2,
            FLAG_GAME_DVR_FSE_OVERRIDE,
        ),
        (|input| input.has_tdr_delay = 1, FLAG_TDR_DELAY_OVERRIDE),
        (|input| input.thumbnail_autorun = 3, FLAG_THUMBNAIL_AUTORUN),
        (
            |input| input.thumbnail_wow_autorun = 3,
            FLAG_THUMBNAIL_WOW_AUTORUN,
        ),
        (
            |input| input.disable_paging_executive = 1,
            FLAG_DISABLE_PAGING_EXECUTIVE,
        ),
        (
            |input| input.system_responsiveness = 19,
            FLAG_SYSTEM_RESPONSIVENESS_OVERRIDE,
        ),
        (|input| input.auto_end_tasks_is_one = 1, FLAG_AUTO_END_TASKS),
        (|input| input.no_auto_update = 1, FLAG_WU_NO_AUTO_UPDATE),
    ];
    for (apply, flag) in cases {
        let mut input = default_clean_input();
        apply(&mut input);
        assert_eq!(eval_bad_tweaks(&input), flag, "{flag:#x}");
    }
}

#[test]
fn both_overlay_forms_count_as_the_same_override() {
    let mut input = default_clean_input();
    input.overlay_test_mode = 5;
    assert_eq!(eval_bad_tweaks(&input), FLAG_MPO_DISABLED_OVERRIDE);

    let mut input = default_clean_input();
    input.enable_overlay = 0;
    assert_eq!(eval_bad_tweaks(&input), FLAG_MPO_DISABLED_OVERRIDE);

    // The overlay test mode is only an override at its raised value.
    let mut input = default_clean_input();
    input.overlay_test_mode = 4;
    assert_eq!(eval_bad_tweaks(&input), 0);
}

#[test]
fn a_timeout_counts_only_when_the_key_exists_and_is_aggressive() {
    let mut input = default_clean_input();
    input.has_hung_app_timeout = 1;
    input.hung_app_timeout = 2000;
    assert_eq!(eval_bad_tweaks(&input), FLAG_HUNG_APP_TIMEOUT_AGGRESSIVE);

    let mut input = default_clean_input();
    input.has_wait_to_kill_app_timeout = 1;
    input.wait_to_kill_app_timeout = 2000;
    assert_eq!(eval_bad_tweaks(&input), FLAG_WAIT_TO_KILL_APP_AGGRESSIVE);

    let mut input = default_clean_input();
    input.has_wait_to_kill_service_timeout = 1;
    input.wait_to_kill_service_timeout = 2000;
    assert_eq!(eval_bad_tweaks(&input), FLAG_WAIT_TO_KILL_SVC_OVERRIDE);

    // One millisecond past the aggressive window, and a missing key, are clean.
    let mut input = default_clean_input();
    input.has_hung_app_timeout = 1;
    input.hung_app_timeout = 2001;
    assert_eq!(eval_bad_tweaks(&input), 0);

    let mut input = default_clean_input();
    input.has_wait_to_kill_app_timeout = 1;
    input.wait_to_kill_app_timeout = 2001;
    assert_eq!(eval_bad_tweaks(&input), 0);

    let mut input = default_clean_input();
    input.hung_app_timeout = 500;
    assert_eq!(eval_bad_tweaks(&input), 0);

    // The shipped shutdown timeout is not an override; any other is.
    let mut input = default_clean_input();
    input.has_wait_to_kill_service_timeout = 1;
    input.wait_to_kill_service_timeout = 5000;
    assert_eq!(eval_bad_tweaks(&input), 0);
}

#[test]
fn the_svchost_split_flags_need_the_key_and_their_own_shape() {
    let mut input = default_clean_input();
    input.has_svchost_split_int = 1;
    input.svchost_split_raw = -1;
    assert_eq!(eval_bad_tweaks(&input), FLAG_SVCHOST_SPLIT_UINT_MAX);

    // The same raw value without the key is not an override.
    let mut input = default_clean_input();
    input.svchost_split_raw = -1;
    assert_eq!(eval_bad_tweaks(&input), 0);

    let mut input = default_clean_input();
    input.svchost_split_int_value = 8 * 1024 * 1024;
    input.ram_kb = 8 * 1024 * 1024;
    assert_eq!(eval_bad_tweaks(&input), FLAG_SVCHOST_SPLIT_RAM_SIZED);

    // A split value without a RAM reading cannot be judged.
    let mut input = default_clean_input();
    input.svchost_split_int_value = 8 * 1024 * 1024;
    assert_eq!(eval_bad_tweaks(&input), 0);
}

#[test]
fn a_ram_sized_split_allows_a_twentieth_with_a_64_mib_floor() {
    // Small machines get the floor, so the tolerance is 65_536 either way.
    assert!(ram_sized_split(65_536, 0));
    assert!(ram_sized_split(1_000_000 + 65_536, 1_000_000));
    assert!(!ram_sized_split(1_000_000 + 65_537, 1_000_000));
    // Above 1.3 GiB the twentieth wins: 10 GB of RAM tolerates 512 MB.
    let ram = 10_000_000;
    assert!(ram_sized_split(ram + 500_000, ram));
    assert!(!ram_sized_split(ram + 500_001, ram));
    // The comparison is absolute, so a smaller value is judged the same way.
    assert!(ram_sized_split(ram - 500_000, ram));
}

#[test]
fn reserved_storage_is_only_clean_when_the_shipped_value_is_gone() {
    let mut input = default_clean_input();
    input.shipped_with_reserves = 0;
    assert_eq!(eval_bad_tweaks(&input), FLAG_RESERVED_STORAGE_DISABLED);

    let mut input = default_clean_input();
    input.no_auto_update = 2;
    assert_eq!(eval_bad_tweaks(&input), 0);
}
