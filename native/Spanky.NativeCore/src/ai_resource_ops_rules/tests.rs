use super::background::{
    spanky_ai_ops_bg_is_canonical_pref_noop, spanky_ai_ops_bg_preference_from_flags,
    spanky_ai_ops_bg_same_startup_locator, BG_PREF_KEEP, BG_PREF_UNKNOWN, BG_PREF_UNUSED,
};
use super::classification::{
    spanky_ai_ops_classify_driver_disposition, spanky_ai_ops_classify_item_kind,
    DRIVER_DISP_OBSERVE, DRIVER_DISP_RELINQUISH_EXTERNAL_RESTORE,
    DRIVER_DISP_RESTORE_ATTACHED_DEVICE, DRIVER_DISP_RESTORE_HOLD_EXPIRED, ITEM_KIND_DRIVER,
    ITEM_KIND_SERVICE, ITEM_KIND_TASK,
};
use super::controllers::{
    spanky_ai_ops_service_baseline_stable, spanky_ai_ops_service_post_controller_gate,
    spanky_ai_ops_service_pre_controller_gate, SVC_POST_BLOCK_CANNOT_STOP,
    SVC_POST_BLOCK_RECENT_DEMAND, SVC_POST_BLOCK_RUNNING_DEPENDENTS,
    SVC_POST_BLOCK_UNKNOWN_START_RETAIN, SVC_POST_HOLD_RELEASE_CHECK, SVC_POST_OBSERVE,
    SVC_POST_RESET_OBSERVATION, SVC_POST_VERIFIED_EXTERNAL_OVERRIDE,
    SVC_POST_WAKEUP_RELINQUISH_EXTERNAL, SVC_POST_WAKEUP_RESTORE_OWNED,
    SVC_PRE_BLOCK_UNTRUSTED_OWNED, SVC_PRE_PROCEED, SVC_PRE_RESET_OBSERVATION,
};
use super::inputs::{
    AiDriverDispositionInput, AiInterruptedRecoveryInput, AiServicePostControllerInput,
};
use super::intervals::{
    spanky_ai_ops_is_within_monotonic_interval, spanky_ai_ops_is_within_recent_interval,
    spanky_ai_ops_should_run_monotonic_deep_scan,
};
use super::plans::{
    spanky_ai_ops_plan_interrupted_recovery, spanky_ai_ops_plan_service_candidate_apply,
    spanky_ai_ops_plan_service_restore_writes, spanky_ai_ops_plan_task_schedule_restore,
    RECOVER_SVC_RELINQUISH_REFA_RETAINED, SVC_APPLY_FLAG_DEMOTE_AUTO_TO_DEMAND,
    SVC_APPLY_FLAG_STOP_SERVICE, SVC_APPLY_REJECT_CANNOT_STOP, SVC_RESTORE_FLAG_START_SERVICE,
    SVC_RESTORE_FLAG_WRITE_START, TASK_RESTORE_ABANDON_EXTERNAL_DISABLE_REFA,
    TASK_RESTORE_ABANDON_EXTERNAL_REENABLE, TASK_RESTORE_ALREADY_ENABLED_RELINQUISH,
    TASK_RESTORE_ENABLE_AND_VERIFY, TASK_RESTORE_REJECT_MISSING_ORIGINAL,
};
fn to_wide(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

fn encode_locator(
    hive: i32,
    view: i32,
    id: Option<&str>,
    name: Option<&str>,
    run_path: Option<&str>,
    source_kind: Option<&str>,
    source_id: Option<&str>,
) -> Vec<u8> {
    let mut out = Vec::new();
    out.extend_from_slice(&(hive as u32).to_le_bytes());
    out.extend_from_slice(&(view as u32).to_le_bytes());
    for opt in [id, name, run_path, source_kind, source_id] {
        match opt {
            None => out.extend_from_slice(&u32::MAX.to_le_bytes()),
            Some(s) => {
                out.extend_from_slice(&(s.len() as u32).to_le_bytes());
                out.extend_from_slice(s.as_bytes());
            }
        }
    }
    out
}

#[test]
fn bg_preference_flags_and_locator_comparison() {
    // Keep takes precedence over Unused regardless of both bits set
    let flags = (1u64 << 2) | (1u64 << 12) | (1u64 << 13);
    assert_eq!(
        spanky_ai_ops_bg_preference_from_flags(flags, 2, 10),
        BG_PREF_KEEP
    );
    assert_eq!(
        spanky_ai_ops_bg_preference_from_flags(flags, 3, 10),
        BG_PREF_UNUSED
    );
    assert_eq!(
        spanky_ai_ops_bg_preference_from_flags(flags, 0, 10),
        BG_PREF_UNKNOWN
    );
    assert_eq!(spanky_ai_ops_bg_preference_from_flags(flags, 10, 10), -1);

    assert_eq!(spanky_ai_ops_bg_is_canonical_pref_noop(0, 1, 1, 1, 1), 1);
    assert_eq!(spanky_ai_ops_bg_is_canonical_pref_noop(1, 1, 1, 1, 1), 0);
    assert_eq!(spanky_ai_ops_bg_is_canonical_pref_noop(0, 1, 1, 1, 2), 0);
    assert_eq!(spanky_ai_ops_bg_is_canonical_pref_noop(2, 1, 1, 1, 1), -1);

    let a = encode_locator(
        1,
        64,
        Some("hkcu|64|run|Spotify"),
        Some("Spotify"),
        Some("Software\\Run"),
        Some("Registry"),
        None,
    );
    let b = encode_locator(
        1,
        64,
        Some("HKCU|64|RUN|SPOTIFY"),
        Some("spotify"),
        Some("software\\run"),
        Some("registry"),
        None,
    );
    let c = encode_locator(
        2,
        64,
        Some("hkcu|64|run|Spotify"),
        Some("Spotify"),
        Some("Software\\Run"),
        Some("Registry"),
        None,
    );
    let non_ascii = encode_locator(1, 64, Some("Příliš"), Some("A"), Some("B"), Some("C"), None);
    unsafe {
        assert_eq!(
            spanky_ai_ops_bg_same_startup_locator(a.as_ptr(), a.len(), b.as_ptr(), b.len()),
            1
        );
        assert_eq!(
            spanky_ai_ops_bg_same_startup_locator(a.as_ptr(), a.len(), c.as_ptr(), c.len()),
            0
        );
        assert_eq!(
            spanky_ai_ops_bg_same_startup_locator(
                non_ascii.as_ptr(),
                non_ascii.len(),
                non_ascii.as_ptr(),
                non_ascii.len()
            ),
            -1
        );
    }
}

#[test]
fn monotonic_cadence_and_recent_interval() {
    const FREQ: i64 = 10_000;
    const T0: i64 = 100_000;
    let five_sec_ticks = 5 * 10_000_000;
    assert_eq!(
        spanky_ai_ops_is_within_monotonic_interval(T0, T0 + 5 * FREQ - 1, FREQ, five_sec_ticks),
        1
    );
    assert_eq!(
        spanky_ai_ops_is_within_monotonic_interval(T0, T0 + 5 * FREQ, FREQ, five_sec_ticks),
        0
    );
    assert_eq!(
        spanky_ai_ops_is_within_monotonic_interval(T0, T0 - 1, FREQ, five_sec_ticks),
        0
    );

    unsafe {
        let mut next = 0i64;
        assert_eq!(
            spanky_ai_ops_should_run_monotonic_deep_scan(0, T0, FREQ, five_sec_ticks, &mut next),
            1
        );
        assert_eq!(next, T0);

        assert_eq!(
            spanky_ai_ops_should_run_monotonic_deep_scan(
                next,
                T0 + 4 * FREQ,
                FREQ,
                five_sec_ticks,
                &mut next
            ),
            0
        );
        assert_eq!(next, T0);

        // Backward counter rebaselines and defers
        assert_eq!(
            spanky_ai_ops_should_run_monotonic_deep_scan(
                T0 + 100 * FREQ,
                T0,
                FREQ,
                five_sec_ticks,
                &mut next
            ),
            0
        );
        assert_eq!(next, T0);
    }

    assert_eq!(spanky_ai_ops_is_within_recent_interval(1000, 1500, 1000), 1);
    assert_eq!(spanky_ai_ops_is_within_recent_interval(1000, 2000, 1000), 0);
    assert_eq!(spanky_ai_ops_is_within_recent_interval(0, 1500, 1000), 0);
    assert_eq!(spanky_ai_ops_is_within_recent_interval(2000, 1500, 1000), 0);
}

#[test]
fn driver_and_service_disposition_classifiers() {
    let base_driver = AiDriverDispositionInput {
        managed: 0,
        sleeping: 0,
        installed: 1,
        windows_owned: 1,
        type_eligible: 1,
        attached_device: 0,
        should_release_hold: 0,
        original_is_demand: 1,
        can_restore_attached: 1,
        quiet_enough: 1,
        start_type_eligible: 1,
        reserved0: 0,
        start_type: 3,
    };
    unsafe {
        assert_eq!(
            spanky_ai_ops_classify_driver_disposition(&base_driver),
            DRIVER_DISP_OBSERVE
        );
        let mut hold_exp = base_driver;
        hold_exp.managed = 1;
        hold_exp.sleeping = 1;
        hold_exp.start_type = 4;
        hold_exp.should_release_hold = 1;
        assert_eq!(
            spanky_ai_ops_classify_driver_disposition(&hold_exp),
            DRIVER_DISP_RESTORE_HOLD_EXPIRED
        );
        let mut attached = base_driver;
        attached.managed = 1;
        attached.sleeping = 1;
        attached.start_type = 4;
        attached.attached_device = 1;
        assert_eq!(
            spanky_ai_ops_classify_driver_disposition(&attached),
            DRIVER_DISP_RESTORE_ATTACHED_DEVICE
        );
        let mut ext = base_driver;
        ext.managed = 1;
        ext.sleeping = 1;
        ext.start_type = 3;
        assert_eq!(
            spanky_ai_ops_classify_driver_disposition(&ext),
            DRIVER_DISP_RELINQUISH_EXTERNAL_RESTORE
        );
    }

    assert_eq!(spanky_ai_ops_service_baseline_stable(0.75), 1);
    assert_eq!(spanky_ai_ops_service_baseline_stable(0.74), 0);
    assert_eq!(spanky_ai_ops_service_baseline_stable(f64::NAN), 0);

    assert_eq!(
        spanky_ai_ops_service_pre_controller_gate(0, 0, 0, 1, 1),
        SVC_PRE_RESET_OBSERVATION
    );
    assert_eq!(
        spanky_ai_ops_service_pre_controller_gate(1, 1, 0, 0, 0),
        SVC_PRE_BLOCK_UNTRUSTED_OWNED
    );
    assert_eq!(
        spanky_ai_ops_service_pre_controller_gate(0, 0, 1, 1, 1),
        SVC_PRE_PROCEED
    );

    let base_svc = AiServicePostControllerInput {
        managed: 0,
        sleeping: 0,
        performance_verified: 0,
        status_running: 1,
        wakeup_restore_owned: 0,
        start_mode_still_owned: 1,
        should_release_hold: 0,
        has_recent_demand: 0,
        quiet_enough: 1,
        can_stop: 1,
        has_running_dependents: 0,
        reserved0: 0,
        live_start: 2,
    };
    unsafe {
        assert_eq!(
            spanky_ai_ops_service_post_controller_gate(&base_svc),
            SVC_POST_OBSERVE
        );
        let mut wake = base_svc;
        wake.managed = 1;
        wake.sleeping = 1;
        wake.wakeup_restore_owned = 1;
        assert_eq!(
            spanky_ai_ops_service_post_controller_gate(&wake),
            SVC_POST_WAKEUP_RESTORE_OWNED
        );
    }
}

#[test]
fn restore_and_recovery_planners() {
    unsafe {
        let svc = to_wide("service");
        let task = to_wide("TASK");
        let drv = to_wide("Driver");
        assert_eq!(
            spanky_ai_ops_classify_item_kind(svc.as_ptr()),
            ITEM_KIND_SERVICE
        );
        assert_eq!(
            spanky_ai_ops_classify_item_kind(task.as_ptr()),
            ITEM_KIND_TASK
        );
        assert_eq!(
            spanky_ai_ops_classify_item_kind(drv.as_ptr()),
            ITEM_KIND_DRIVER
        );
    }

    assert_eq!(
        spanky_ai_ops_plan_task_schedule_restore(0, 0, 0),
        TASK_RESTORE_REJECT_MISSING_ORIGINAL
    );
    assert_eq!(
        spanky_ai_ops_plan_task_schedule_restore(1, 1, 0),
        TASK_RESTORE_ABANDON_EXTERNAL_REENABLE
    );
    assert_eq!(
        spanky_ai_ops_plan_task_schedule_restore(1, 0, 1),
        TASK_RESTORE_ABANDON_EXTERNAL_DISABLE_REFA
    );
    assert_eq!(
        spanky_ai_ops_plan_task_schedule_restore(1, 0, 0),
        TASK_RESTORE_ENABLE_AND_VERIFY
    );
    assert_eq!(
        spanky_ai_ops_plan_task_schedule_restore(1, 1, 1),
        TASK_RESTORE_ALREADY_ENABLED_RELINQUISH
    );

    let rec = AiInterruptedRecoveryInput {
        is_unowned_pending: 0,
        is_pending: 0,
        has_mismatch: 0,
        original_task_enabled_true: 1,
        start_unknown: 0,
        start_still_owned: 1,
        is_reference_a: 1,
        reserved0: 0,
        item_kind: ITEM_KIND_SERVICE,
    };
    unsafe {
        assert_eq!(
            spanky_ai_ops_plan_interrupted_recovery(&rec),
            RECOVER_SVC_RELINQUISH_REFA_RETAINED
        );
    }

    assert_eq!(
        spanky_ai_ops_plan_service_restore_writes(1, 2, 3, 1, 1),
        SVC_RESTORE_FLAG_WRITE_START | SVC_RESTORE_FLAG_START_SERVICE
    );
    assert_eq!(
        spanky_ai_ops_plan_service_candidate_apply(0, 0, 1, 2),
        SVC_APPLY_REJECT_CANNOT_STOP
    );
    assert_eq!(
        spanky_ai_ops_plan_service_candidate_apply(0, 1, 1, 2),
        SVC_APPLY_FLAG_STOP_SERVICE | SVC_APPLY_FLAG_DEMOTE_AUTO_TO_DEMAND
    );
}

#[test]
fn post_controller_gates_keep_each_reason_and_its_order() {
    let base = AiServicePostControllerInput {
        managed: 0,
        sleeping: 0,
        performance_verified: 0,
        status_running: 1,
        wakeup_restore_owned: 0,
        start_mode_still_owned: 1,
        should_release_hold: 0,
        has_recent_demand: 0,
        quiet_enough: 1,
        can_stop: 1,
        has_running_dependents: 0,
        reserved0: 0,
        live_start: 2,
    };
    let gate = |input: &AiServicePostControllerInput| unsafe {
        spanky_ai_ops_service_post_controller_gate(input)
    };

    // Nejdřív se ptáme na uvolnění držené hodnoty, pak na čerstvou poptávku.
    let mut release = base;
    release.should_release_hold = 1;
    assert_eq!(gate(&release), SVC_POST_HOLD_RELEASE_CHECK);
    let mut demand = base;
    demand.has_recent_demand = 1;
    assert_eq!(gate(&demand), SVC_POST_BLOCK_RECENT_DEMAND);
    let mut quiet = base;
    quiet.quiet_enough = 0;
    assert_eq!(gate(&quiet), SVC_POST_RESET_OBSERVATION);
    let mut stopped = base;
    stopped.status_running = 0;
    assert_eq!(gate(&stopped), SVC_POST_RESET_OBSERVATION);
    let mut unstoppable = base;
    unstoppable.can_stop = 0;
    assert_eq!(gate(&unstoppable), SVC_POST_BLOCK_CANNOT_STOP);
    let mut dependents = base;
    dependents.has_running_dependents = 1;
    assert_eq!(gate(&dependents), SVC_POST_BLOCK_RUNNING_DEPENDENTS);

    // Spící držená položka má vlastní trojici bran; neznámý start vyhrává.
    let mut sleep = base;
    sleep.managed = 1;
    sleep.sleeping = 1;
    let mut unknown_start = sleep;
    unknown_start.live_start = -1;
    assert_eq!(gate(&unknown_start), SVC_POST_BLOCK_UNKNOWN_START_RETAIN);
    assert_eq!(gate(&sleep), SVC_POST_WAKEUP_RELINQUISH_EXTERNAL);
    let mut restore_owned = sleep;
    restore_owned.wakeup_restore_owned = 1;
    assert_eq!(gate(&restore_owned), SVC_POST_WAKEUP_RESTORE_OWNED);
    let mut verified = sleep;
    verified.status_running = 0;
    verified.performance_verified = 1;
    verified.start_mode_still_owned = 0;
    assert_eq!(gate(&verified), SVC_POST_VERIFIED_EXTERNAL_OVERRIDE);

    // Když žádná spící brána neodpoví, rozhodují brány pro bdělou položku.
    let mut awake_fallback = verified;
    awake_fallback.performance_verified = 0;
    assert_eq!(gate(&awake_fallback), SVC_POST_RESET_OBSERVATION);

    // Neplatný příznak i nulový vstup jsou odmítnutí, ne náhodný stav.
    let mut invalid = base;
    invalid.managed = 2;
    assert_eq!(gate(&invalid), -1);
    assert_eq!(
        unsafe { spanky_ai_ops_service_post_controller_gate(std::ptr::null()) },
        -1
    );
}
