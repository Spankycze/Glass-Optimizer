use super::evidence::{trim_units, AiItemEvidence};
use super::feedback::{feedback_evaluate, feedback_evaluate_aba, AiFeedbackResult, FeedbackReason};
use super::measured::spanky_ai_measured_evaluate;
use super::observation::{
    spanky_ai_candidate_observation_seconds, spanky_ai_quiet_sample_and_next_epoch,
    spanky_ai_window_status,
};
use super::ordering::spanky_ai_ordered_indices;
use super::policy::classify_blocked;
use super::workload::parse_workload_enum;
use super::*;

const DAY: i64 = 24 * 3600 * TPS;
const NOW: i64 = 639_000_000_000_000_000;

fn units(value: &str) -> Vec<u16> {
    value.encode_utf16().collect()
}

/// Journal strings cross the ABI as NUL-terminated UTF-16; over-long or
/// unterminated buffers fail closed, so every fixture carries its terminator.
fn cstr(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

fn nullable(value: Option<(i64, u8)>) -> (i64, u8) {
    value.unwrap_or((0, KIND_NULL))
}

struct Item {
    kind: Vec<u16>,
    id: Vec<u16>,
    blocked: Vec<u16>,
    last_action: Vec<u16>,
    pending: Vec<u16>,
    benefit_abs: f64,
    benefit_percent: f64,
    ram_mib: f64,
    proof: Option<(i64, u8)>,
    cooldown: Option<(i64, u8)>,
    feat_use: Option<(i64, u8)>,
    feat_obs: Option<(i64, u8)>,
    managed: bool,
    sleeping: bool,
    perf_verified: bool,
    present: bool,
    usage: i32,
    rollbacks: i32,
    failed: i32,
}

impl Item {
    fn new(kind: &str, id: &str) -> Self {
        Self {
            kind: cstr(kind),
            id: cstr(id),
            blocked: cstr(""),
            last_action: cstr("none"),
            pending: cstr(""),
            benefit_abs: 0.0,
            benefit_percent: 0.0,
            ram_mib: f64::NAN,
            proof: None,
            cooldown: None,
            feat_use: None,
            feat_obs: None,
            managed: false,
            sleeping: false,
            perf_verified: false,
            present: true,
            usage: 0,
            rollbacks: 0,
            failed: 0,
        }
    }

    fn proven(mut self, abs: f64, percent: f64, proof: (i64, u8)) -> Self {
        self.benefit_abs = abs;
        self.benefit_percent = percent;
        self.proof = Some(proof);
        self
    }

    fn evidence(&self) -> AiItemEvidence {
        let (proof_ticks, proof_kind) = nullable(self.proof);
        let (cooldown_ticks, cooldown_kind) = nullable(self.cooldown);
        let (feat_use_ticks, feat_use_kind) = nullable(self.feat_use);
        let (feat_obs_ticks, feat_obs_kind) = nullable(self.feat_obs);
        AiItemEvidence {
            kind: self.kind.as_ptr(),
            id: self.id.as_ptr(),
            blocked_reason: self.blocked.as_ptr(),
            last_action: self.last_action.as_ptr(),
            pending_mutation: self.pending.as_ptr(),
            benefit_abs: self.benefit_abs,
            benefit_percent: self.benefit_percent,
            ram_mib: self.ram_mib,
            proof_ticks,
            proof_kind,
            cooldown_ticks,
            cooldown_kind,
            feat_use_ticks,
            feat_use_kind,
            feat_obs_ticks,
            feat_obs_kind,
            managed: u8::from(self.managed),
            sleeping: u8::from(self.sleeping),
            performance_verified: u8::from(self.perf_verified),
            present: u8::from(self.present),
            feature_usage: self.usage,
            rollbacks: self.rollbacks,
            failed_trials: self.failed,
            verification_samples: 0,
            feature_observation_samples: 0,
        }
    }
}

#[test]
fn ffi_struct_sizes_stay_pinned_to_the_managed_mirrors() {
    assert_eq!(std::mem::size_of::<AiItemEvidence>(), 128);
    assert_eq!(std::mem::size_of::<AiFeedbackResult>(), 72);
}

#[test]
fn candidate_observation_seconds_follow_proof_age_and_fall_back_to_the_usual_duration() {
    let seconds = |item: &Item, configured: i32| unsafe {
        spanky_ai_candidate_observation_seconds(
            configured,
            item.kind.as_ptr(),
            &item.evidence(),
            NOW,
            KIND_UTC,
        )
    };

    let service = Item::new("service", "svc-1").proven(1.0, 25.0, (NOW - DAY / 2, KIND_UTC));
    assert_eq!(seconds(&service, STANDARD_OBSERVATION), 75);
    let service = Item::new("service", "svc-1").proven(1.0, 25.0, (NOW - 2 * DAY, KIND_UTC));
    assert_eq!(seconds(&service, STANDARD_OBSERVATION), 90);
    let service = Item::new("service", "svc-1").proven(1.0, 25.0, (NOW - 4 * DAY, KIND_UTC));
    assert_eq!(seconds(&service, STANDARD_OBSERVATION), 105);

    let task = Item::new("task", "task-1").proven(1.0, 25.0, (NOW - DAY / 2, KIND_UTC));
    assert_eq!(seconds(&task, STANDARD_OBSERVATION), 60);
    let task = Item::new("task", "task-1").proven(1.0, 25.0, (NOW - 2 * DAY, KIND_UTC));
    assert_eq!(seconds(&task, STANDARD_OBSERVATION), 70);
    let task = Item::new("task", "task-1").proven(1.0, 25.0, (NOW - 4 * DAY, KIND_UTC));
    assert_eq!(seconds(&task, STANDARD_OBSERVATION), 80);

    // No proof, a non-UTC proof and a configured override all keep the usual duration.
    let unproven = Item::new("service", "svc-1");
    assert_eq!(seconds(&unproven, STANDARD_OBSERVATION), 120);
    let local = Item::new("service", "svc-1").proven(1.0, 25.0, (NOW - DAY / 2, 0));
    assert_eq!(seconds(&local, STANDARD_OBSERVATION), 120);
    let override_seconds =
        Item::new("service", "svc-1").proven(1.0, 25.0, (NOW - DAY / 2, KIND_UTC));
    assert_eq!(seconds(&override_seconds, 45), 45);

    let driver = Item::new("driver", "disk");
    assert_eq!(seconds(&driver, STANDARD_OBSERVATION), STANDARD_OBSERVATION);
    assert_eq!(
        unsafe {
            spanky_ai_candidate_observation_seconds(
                STANDARD_OBSERVATION,
                std::ptr::null(),
                std::ptr::null(),
                NOW,
                KIND_UTC,
            )
        },
        -1
    );
}

#[test]
fn blocked_classification_trims_whitespace_and_matches_learned_protection_prefixes() {
    assert_eq!(classify_blocked(&units("")), CAT_NONE);
    assert_eq!(classify_blocked(&units(" \t\r\n")), CAT_NONE);
    assert_eq!(trim_units(&units(" \t x \r\n")), units("x").as_slice());

    assert_eq!(
        classify_blocked(&units("  Not installed  ")),
        CAT_UNAVAILABLE
    );
    assert_eq!(
        classify_blocked(&units("service status unreadable")),
        CAT_UNREADABLE
    );
    assert_eq!(
        classify_blocked(&units("task status unreadable")),
        CAT_UNREADABLE
    );
    assert_eq!(
        classify_blocked(&units("not installed/unreadable")),
        CAT_UNREADABLE
    );
    assert_eq!(classify_blocked(&units("critical denylist")), CAT_PROTECTED);
    assert_eq!(
        classify_blocked(&units("running dependent service")),
        CAT_PROTECTED
    );
    assert_eq!(
        classify_blocked(&units("service nelze bezpečně zastavit")),
        CAT_PROTECTED
    );
    assert_eq!(
        classify_blocked(&units(
            "confirmed recent device use; service trial deferred"
        )),
        CAT_PROTECTED
    );
    // A repeat recovery is recognised anywhere in the reason, not only as a whole.
    assert_eq!(
        classify_blocked(&units("opakovaně obnoveno systémem: explorer")),
        CAT_PROTECTED
    );
    assert_eq!(
        classify_blocked(&units("manual recovery required")),
        CAT_PROTECTED
    );

    assert_eq!(
        classify_blocked(&units("AI learned protection")),
        CAT_PROTECTED
    );
    assert_eq!(
        classify_blocked(&units("ai learned protection: explorer")),
        CAT_PROTECTED
    );
    // A letter or digit right after the prefix is a different reason, not a learned lock.
    assert_eq!(
        classify_blocked(&units("AI learned protection2")),
        CAT_OTHER
    );
    assert_eq!(
        classify_blocked(&units("task is active or scheduled: Backup")),
        CAT_PROTECTED
    );
    assert_eq!(
        classify_blocked(&units("task is active or scheduled:   ")),
        CAT_OTHER
    );
    assert_eq!(
        classify_blocked(&units("ruční obnova nutná")),
        CAT_PROTECTED
    );
    assert_eq!(classify_blocked(&units("něco jiného")), CAT_OTHER);
}

#[test]
fn window_status_reports_the_first_closed_gate_in_order() {
    // ABI order: enabled, background, quiet, smoothness, decision, aba, stable,
    // telemetry, recovery, real idle. The reason is readable but unused here.
    let cases: [([u8; 10], i32); 8] = [
        ([0, 1, 1, 1, 1, 0, 1, 1, 0, 1], 0),
        ([1, 1, 1, 1, 1, 0, 1, 1, 1, 1], 1),
        ([1, 1, 1, 1, 1, 1, 1, 1, 0, 1], 2),
        ([1, 1, 1, 1, 1, 0, 1, 0, 0, 1], 3),
        ([1, 0, 1, 1, 1, 0, 1, 1, 0, 1], 4),
        ([1, 1, 0, 1, 1, 0, 1, 1, 0, 1], 5),
        ([1, 1, 1, 0, 1, 0, 1, 1, 0, 1], 6),
        ([1, 1, 1, 1, 1, 0, 1, 1, 0, 0], 7),
    ];
    let reason = cstr("ready");
    for (flags, expected) in cases {
        let status = unsafe {
            spanky_ai_window_status(
                flags[0],
                flags[1],
                flags[2],
                flags[3],
                flags[4],
                flags[5],
                flags[6],
                flags[7],
                flags[8],
                flags[9],
                reason.as_ptr(),
            )
        };
        assert_eq!(status, expected, "flags {flags:?}");
    }

    // A gate below an open one is what decides when everything above it is open.
    let open_but_no_pressure =
        unsafe { spanky_ai_window_status(1, 1, 1, 1, 1, 0, 0, 1, 0, 1, reason.as_ptr()) };
    assert_eq!(open_but_no_pressure, 12);
    let all_open =
        unsafe { spanky_ai_window_status(1, 1, 1, 1, 1, 0, 1, 1, 0, 1, reason.as_ptr()) };
    assert_eq!(all_open, 13);
    // A null reason reads as the empty one, which names no engine reason.
    let no_reason =
        unsafe { spanky_ai_window_status(1, 1, 1, 1, 0, 0, 1, 1, 0, 1, std::ptr::null()) };
    assert_eq!(no_reason, 11);
}

#[test]
fn window_status_names_the_engine_reason_of_a_denied_decision() {
    let denied = |reason: &str| unsafe {
        spanky_ai_window_status(1, 1, 1, 1, 0, 0, 1, 1, 0, 1, cstr(reason).as_ptr())
    };
    assert_eq!(denied("another experiment active"), 8);
    assert_eq!(denied("stale decision context"), 9);
    assert_eq!(denied("invalid decision metadata"), 9);
    assert_eq!(denied("invalid system telemetry"), 9);
    assert_eq!(denied("current AI self telemetry unavailable"), 10);
    // Anything else is the generic refusal, including a near miss of a named one.
    assert_eq!(denied("Another experiment active"), 11);
    assert_eq!(denied("something else"), 11);
}

#[test]
fn window_status_refuses_a_reason_it_cannot_read_as_utf16() {
    // A lone high surrogate and an unaligned pointer both make the reason
    // unreadable, which is refused before any gate or the enabled flag is read.
    let lone_surrogate = [0xd800_u16, 0];
    let unaligned_storage = [0_u8; 4];
    let unaligned = unaligned_storage.as_ptr().wrapping_add(1) as *const u16;
    for reason in [lone_surrogate.as_ptr(), unaligned] {
        // Flags: everything open, so only the unreadable reason can refuse.
        assert_eq!(
            unsafe { spanky_ai_window_status(1, 1, 1, 1, 1, 0, 1, 1, 0, 1, reason) },
            -1
        );
        assert_eq!(
            unsafe { spanky_ai_window_status(0, 1, 1, 1, 1, 0, 1, 1, 0, 1, reason) },
            -1
        );
    }
}

#[test]
fn workload_enum_parses_names_numbers_and_rejects_the_rest() {
    assert_eq!(parse_workload_enum(&units("Game")), Some(4));
    assert_eq!(parse_workload_enum(&units("Unknown")), Some(0));
    assert_eq!(parse_workload_enum(&units(" idle , Background ")), Some(3));
    assert_eq!(parse_workload_enum(&units("1,2")), Some(3));
    assert_eq!(parse_workload_enum(&units("+4")), Some(4));
    assert_eq!(parse_workload_enum(&units("-1")), Some(-1));

    assert_eq!(parse_workload_enum(&units("")), None);
    assert_eq!(parse_workload_enum(&units("Game,")), None);
    assert_eq!(parse_workload_enum(&units("gamer")), None);
    assert_eq!(parse_workload_enum(&units("--1")), None);
    assert_eq!(parse_workload_enum(&units("1.5")), None);
    assert_eq!(parse_workload_enum(&units("+")), None);
    assert_eq!(parse_workload_enum(&units("2147483648")), None);
    assert_eq!(parse_workload_enum(&units("-2147483649")), None);
    assert_eq!(parse_workload_enum(&units("99999999999")), None);
}

#[test]
fn ordered_indices_skip_absent_evidence_and_rotate_the_proven_candidate_first() {
    let kind = cstr("service");
    let mut absent = [0i32; 1];
    unsafe {
        assert_eq!(
            spanky_ai_ordered_indices(
                kind.as_ptr(),
                std::ptr::null(),
                1,
                0,
                std::ptr::null(),
                NOW,
                KIND_UTC,
                absent.as_mut_ptr(),
            ),
            -1
        );
        assert_eq!(
            spanky_ai_ordered_indices(
                kind.as_ptr(),
                std::ptr::null(),
                MAX_ITEMS + 1,
                0,
                std::ptr::null(),
                NOW,
                KIND_UTC,
                absent.as_mut_ptr(),
            ),
            -1
        );
        assert_eq!(
            spanky_ai_ordered_indices(
                kind.as_ptr(),
                std::ptr::null(),
                0,
                0,
                std::ptr::null(),
                NOW,
                KIND_UTC,
                absent.as_mut_ptr(),
            ),
            0
        );
    }

    let mut items = [
        Item::new("service", "svc-a"),
        Item::new("service", "svc-b"),
        Item::new("service", "svc-c").proven(1.0, 25.0, (NOW - 1_000, KIND_UTC)),
    ];
    items[1].present = false;
    let ids: Vec<*const u16> = items.iter().map(|item| item.id.as_ptr()).collect();
    let evidence: Vec<AiItemEvidence> = items.iter().map(Item::evidence).collect();
    let mut order = [0i32; 3];
    assert_eq!(
        unsafe {
            spanky_ai_ordered_indices(
                kind.as_ptr(),
                ids.as_ptr(),
                ids.len() as u32,
                0,
                evidence.as_ptr(),
                NOW,
                KIND_UTC,
                order.as_mut_ptr(),
            )
        },
        0
    );
    assert_eq!(order, [2, 1, 0]);

    // Both candidates are proven; fewer rollbacks wins regardless of proof age.
    let items = [
        {
            let mut item = Item::new("service", "svc-a").proven(1.0, 25.0, (NOW - 4_000, KIND_UTC));
            item.rollbacks = 1;
            item
        },
        Item::new("service", "svc-b").proven(1.0, 25.0, (NOW - 1_000, KIND_UTC)),
    ];
    let ids: Vec<*const u16> = items.iter().map(|item| item.id.as_ptr()).collect();
    let evidence: Vec<AiItemEvidence> = items.iter().map(Item::evidence).collect();
    let mut order = [0i32; 2];
    assert_eq!(
        unsafe {
            spanky_ai_ordered_indices(
                kind.as_ptr(),
                ids.as_ptr(),
                ids.len() as u32,
                0,
                evidence.as_ptr(),
                NOW,
                KIND_UTC,
                order.as_mut_ptr(),
            )
        },
        0
    );
    assert_eq!(order, [1, 0]);
}

struct MeasuredOut {
    active: i32,
    recent: i32,
    pp: f64,
    percent: f64,
    target_reuse: u8,
    target: [u16; 32],
    target_len: u32,
    date_present: u8,
    date_ticks: i64,
    date_kind: u8,
    ram_present: u8,
    ram: f64,
    managed: i32,
    sleeping: i32,
    blocked: i32,
    managed_services: i32,
    managed_tasks: i32,
    managed_drivers: i32,
}

impl MeasuredOut {
    fn new() -> Self {
        Self {
            active: -1,
            recent: -1,
            pp: -1.0,
            percent: -1.0,
            target_reuse: 9,
            target: [0; 32],
            target_len: 99,
            date_present: 9,
            date_ticks: 9,
            date_kind: 9,
            ram_present: 9,
            ram: -1.0,
            managed: -1,
            sleeping: -1,
            blocked: -1,
            managed_services: -1,
            managed_tasks: -1,
            managed_drivers: -1,
        }
    }

    fn evaluate(
        &mut self,
        evidence: &[AiItemEvidence],
        now_kind: u8,
        include_counts: u8,
        previous: &[u16],
    ) -> i32 {
        unsafe {
            spanky_ai_measured_evaluate(
                evidence.as_ptr(),
                evidence.len() as u32,
                NOW,
                now_kind,
                include_counts,
                previous.as_ptr(),
                &mut self.active,
                &mut self.recent,
                &mut self.pp,
                &mut self.percent,
                &mut self.target_reuse,
                self.target.as_mut_ptr(),
                self.target.len() as u32,
                &mut self.target_len,
                &mut self.date_present,
                &mut self.date_ticks,
                &mut self.date_kind,
                &mut self.ram_present,
                &mut self.ram,
                &mut self.managed,
                &mut self.sleeping,
                &mut self.blocked,
                &mut self.managed_services,
                &mut self.managed_tasks,
                &mut self.managed_drivers,
            )
        }
    }
}

#[test]
fn measured_evaluation_zeroes_every_output_outside_a_utc_clock() {
    let mut out = MeasuredOut::new();
    let previous = cstr("service svc-1");
    assert_eq!(out.evaluate(&[], KIND_NULL, 1, &previous), 0);
    assert_eq!(
        (
            out.active,
            out.recent,
            out.pp,
            out.percent,
            out.managed,
            out.sleeping,
            out.blocked,
            out.managed_services,
            out.managed_tasks,
            out.managed_drivers,
        ),
        (0, 0, 0.0, 0.0, 0, 0, 0, 0, 0, 0)
    );
    assert_eq!(out.target_reuse, 0);
    assert_eq!(out.target_len, 0);
    assert_eq!(out.date_present, 0);
    assert_eq!(out.date_kind, KIND_NULL);
    assert_eq!(out.ram_present, 0);
}

#[test]
fn measured_evaluation_tallies_counts_and_emits_the_latest_target_once() {
    let mut service = Item::new("service", "svc-1").proven(1.0, 25.0, (NOW - 100, KIND_UTC));
    service.ram_mib = 512.5;
    service.managed = true;
    service.sleeping = true;
    service.perf_verified = true;

    let task = Item::new("task", "task-1").proven(0.5, 12.0, (NOW - 500, KIND_UTC));

    let mut driver = Item::new("driver", "disk");
    driver.managed = true;

    let mut learned = Item::new("service", "svc-2");
    learned.blocked = cstr("AI learned protection");

    let items = [service, task, driver, learned];
    let evidence: Vec<AiItemEvidence> = items.iter().map(Item::evidence).collect();

    let mut out = MeasuredOut::new();
    assert_eq!(out.evaluate(&evidence, KIND_UTC, 1, &cstr("")), 0);
    assert_eq!((out.active, out.recent), (1, 2));
    assert_eq!((out.managed, out.sleeping, out.blocked), (2, 1, 1));
    assert_eq!(
        (out.managed_services, out.managed_tasks, out.managed_drivers),
        (1, 0, 1)
    );
    assert_eq!(out.pp, 1.0);
    assert_eq!(out.percent, 25.0);
    assert_eq!(
        (out.date_present, out.date_ticks, out.date_kind),
        (1, NOW - 100, KIND_UTC)
    );
    assert_eq!((out.ram_present, out.ram), (1, 512.5));
    assert_eq!((out.target_reuse, out.target_len), (0, 13));
    assert_eq!(
        String::from_utf16_lossy(&out.target[..out.target_len as usize]),
        "service svc-1"
    );

    // The same target as last run is reported as reusable instead of rewritten.
    let mut reused = MeasuredOut::new();
    assert_eq!(
        reused.evaluate(&evidence, KIND_UTC, 0, &cstr("service svc-1")),
        0
    );
    assert_eq!((reused.target_reuse, reused.target_len), (1, 0));
    assert_eq!((reused.managed, reused.blocked), (0, 0));
}

#[test]
fn feedback_aba_confirms_only_a_recovered_and_repeatable_gain() {
    let confirmed =
        feedback_evaluate_aba(2.5, 1.0, 3, 7.8, Some(0.9), Some(1.1), Some(2.5), Some(2.7));
    assert_eq!(confirmed.accepted, 1);
    assert!(matches!(confirmed.reason, FeedbackReason::AbaConfirmed));
    assert_eq!(confirmed.candidate, 1.0);
    assert_eq!(confirmed.reference, 2.6);
    assert!((confirmed.improvement_absolute - 1.6).abs() < 1e-9);
    assert!((confirmed.median_improvement - 1.6).abs() < 1e-9);

    let beaten =
        feedback_evaluate_aba(2.5, 2.0, 3, 6.6, Some(1.9), Some(2.1), Some(2.1), Some(2.3));
    assert_eq!(beaten.accepted, 0);
    assert!(matches!(beaten.reason, FeedbackReason::ReferenceNotBeaten));

    let not_recovered = feedback_evaluate_aba(
        1.0,
        2.0,
        3,
        12.0,
        Some(1.9),
        Some(2.1),
        Some(3.9),
        Some(4.1),
    );
    assert_eq!(not_recovered.reference, 4.0);
    assert!(matches!(
        not_recovered.reason,
        FeedbackReason::ReferenceDidNotRecover
    ));

    let collecting = feedback_evaluate_aba(1.0, 2.0, 2, 4.0, Some(1.9), Some(2.1), None, None);
    assert!(matches!(
        collecting.reason,
        FeedbackReason::CollectingReference
    ));
    let noisy = feedback_evaluate_aba(2.0, 1.0, 3, 6.0, None, None, None, None);
    assert!(matches!(noisy.reason, FeedbackReason::CandidateNoisy));
}

#[test]
fn single_phase_feedback_reports_the_phase_that_blocks_the_verdict() {
    let invalid_baseline = feedback_evaluate(0.5, 3, 6.0, None, None);
    assert!(matches!(
        invalid_baseline.reason,
        FeedbackReason::BaselineNotMeasurable
    ));
    let collecting = feedback_evaluate(2.0, 1, 1.0, None, None);
    assert!(matches!(
        collecting.reason,
        FeedbackReason::CollectingCandidate
    ));
    let improved = feedback_evaluate(2.0, 3, 3.0, Some(0.9), Some(1.1));
    assert_eq!(improved.accepted, 1);
    assert!(matches!(improved.reason, FeedbackReason::CandidateImproved));
    let no_benefit = feedback_evaluate(1.0, 3, 3.0, Some(0.9), Some(1.1));
    assert_eq!(no_benefit.accepted, 0);
    assert!(matches!(
        no_benefit.reason,
        FeedbackReason::CandidateNoBenefit
    ));
}

fn quiet_sample(
    prev_present: u8,
    prev_ticks: i64,
    ticks: &[i64],
    kinds: &[u8],
    loads: &[f64],
    count: u32,
    comparable: u8,
) -> (i32, i32, u8, i64, u8) {
    let mut action = -9i32;
    let mut present = 9u8;
    let mut epoch_ticks = 9i64;
    let mut epoch_kind = 9u8;
    let code = unsafe {
        spanky_ai_quiet_sample_and_next_epoch(
            prev_present,
            prev_ticks,
            KIND_UTC,
            ticks.as_ptr(),
            kinds.as_ptr(),
            loads.as_ptr(),
            count,
            comparable,
            NOW,
            KIND_UTC,
            1.0,
            &mut action,
            &mut present,
            &mut epoch_ticks,
            &mut epoch_kind,
        )
    };
    (code, action, present, epoch_ticks, epoch_kind)
}

#[test]
fn quiet_sample_and_next_epoch_combines_the_append_decision_with_the_epoch_choice() {
    let previous = NOW - 200 * TPS;
    let ticks = [NOW - 60 * TPS];
    let kinds = [KIND_UTC];
    let loads = [1.0f64];

    // Appended sample keeps the previous quiet epoch start.
    assert_eq!(
        quiet_sample(1, previous, &ticks, &kinds, &loads, 1, 1),
        (0, 2, 1, previous, KIND_UTC)
    );
    // Without a previous start the epoch begins now.
    assert_eq!(
        quiet_sample(0, 0, &ticks, &kinds, &loads, 1, 1),
        (0, 2, 1, NOW, KIND_UTC)
    );
    // A non-comparable window records no epoch at all.
    assert_eq!(
        quiet_sample(1, previous, &ticks, &kinds, &loads, 1, 0),
        (0, 0, 0, 0, 0)
    );
    // More than the four supported slots is rejected before any read.
    assert_eq!(
        quiet_sample(1, previous, &ticks, &kinds, &loads, 5, 1),
        (-1, -9, 9, 9, 9)
    );
}
