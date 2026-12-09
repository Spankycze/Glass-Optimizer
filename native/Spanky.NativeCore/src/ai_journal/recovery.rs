use super::evidence::{eq, evidence, text, whitespace, JournalEvidence};

#[no_mangle]
pub extern "C" fn spanky_ai_retain_experiment_lease(trial: u8, recovery: u8) -> i32 {
    if trial > 1 || recovery > 1 {
        return -1;
    }
    (trial != 0 || recovery != 0) as i32
}

struct OwnedPhases {
    reference: bool,
    candidate: bool,
}

type OwnedRule = fn(i32, i32, &OwnedPhases) -> bool;

fn owned_retain(original: i32, actual: i32, phases: &OwnedPhases) -> bool {
    if !matches!(original, 2 | 3) {
        return false;
    }
    let expected = if !phases.reference && original == 2 {
        3
    } else {
        original
    };
    actual == expected
}

fn owned_sleeping_from_demand(original: i32, actual: i32, phases: &OwnedPhases) -> bool {
    original == 1 && ((phases.reference && actual == 1) || (phases.candidate && actual == 0))
}

fn owned_sleeping_demand_start(original: i32, actual: i32, _phases: &OwnedPhases) -> bool {
    original == 3 && actual == 4
}

fn owned_sleeping_same_start(original: i32, actual: i32, _phases: &OwnedPhases) -> bool {
    original == 3 && actual == 3
}

fn owned_known_phase(_original: i32, _actual: i32, phases: &OwnedPhases) -> bool {
    phases.reference || phases.candidate
}

fn owned_verified_phase(_original: i32, actual: i32, phases: &OwnedPhases) -> bool {
    (phases.reference && actual == 1) || (phases.candidate && actual == 0)
}

const OWNED_RULES: [(u32, OwnedRule); 6] = [
    (0, owned_retain),
    (1, owned_sleeping_from_demand),
    (2, owned_sleeping_demand_start),
    (3, owned_sleeping_same_start),
    (4, owned_known_phase),
    (5, owned_verified_phase),
];

fn owned_rule(mode: u32) -> Option<OwnedRule> {
    OWNED_RULES
        .iter()
        .find(|(code, _)| *code == mode)
        .map(|(_, rule)| *rule)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_owned_state(
    mode: u32,
    original: i32,
    actual: i32,
    phase: *const u16,
    phase_len: i32,
) -> i32 {
    let Some(phase) = text(phase, phase_len) else {
        return -1;
    };
    let Some(rule) = owned_rule(mode) else {
        return -1;
    };
    let phases = OwnedPhases {
        reference: eq(phase, "ReferenceA", true),
        candidate: eq(phase, "CandidateB", true),
    };
    i32::from(rule(original, actual, &phases))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_expected_mutation(
    kind: *const u16,
    kind_len: i32,
    mutation: *const u16,
    mutation_len: i32,
) -> i32 {
    let Some(kind) = text(kind, kind_len) else {
        return -1;
    };
    let Some(mutation) = text(mutation, mutation_len) else {
        return -1;
    };
    ((eq(kind, "service", true) && eq(mutation, "service-stop", false))
        || (eq(kind, "task", true) && eq(mutation, "task-disable", false))
        || (eq(kind, "driver", true) && eq(mutation, "driver-disable", false))) as i32
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_create_intent(ptr: *const JournalEvidence, reapply: u8) -> i32 {
    let Some(e) = evidence(ptr) else { return -1 };
    let Some(kind) = text(e.kind, e.kind_len) else {
        return -1;
    };
    let Some(mutation) = text(e.mutation, e.mutation_len) else {
        return -1;
    };
    let Some(phase) = text(e.phase, e.phase_len) else {
        return -1;
    };
    if reapply > 1 {
        return -1;
    }
    if e.managed == 0
        || !whitespace(mutation)
        || (reapply != 0
            && (e.sleeping != 0 || e.verification_present == 0 || !eq(phase, "ReferenceA", true)))
    {
        return 0;
    }
    if eq(kind, "service", true) && matches!(e.original_start, 2 | 3) {
        return 1;
    }
    if eq(kind, "task", true) && e.original_task_enabled == 1 {
        return 2;
    }
    3
}

type RecoveryRule = fn(i32, i32, u8) -> i32;

fn recovery_retain(original: i32, actual: i32, running: u8) -> i32 {
    if !matches!(original, 2 | 3) {
        return 0;
    }
    let start_unchanged = actual == original;
    let demand_restarted = original == 2 && actual == 3;
    if !start_unchanged && !demand_restarted {
        return 0;
    }
    if running != 0 && start_unchanged {
        return 1;
    }
    2
}

fn recovery_sleeping_demand(original: i32, actual: i32, _running: u8) -> i32 {
    if original != 3 {
        return 0;
    }
    match actual {
        3 => 1,
        4 => 2,
        _ => 0,
    }
}

fn recovery_sleeping_manual(original: i32, actual: i32, _running: u8) -> i32 {
    if original != 1 {
        return 0;
    }
    match actual {
        1 => 1,
        0 => 2,
        _ => -1,
    }
}

const RECOVERY_RULES: [(u32, RecoveryRule); 3] = [
    (0, recovery_retain),
    (1, recovery_sleeping_demand),
    (2, recovery_sleeping_manual),
];

fn recovery_rule(mode: u32) -> Option<RecoveryRule> {
    RECOVERY_RULES
        .iter()
        .find(|(code, _)| *code == mode)
        .map(|(_, rule)| *rule)
}

#[no_mangle]
pub extern "C" fn spanky_ai_recovery_state(
    mode: u32,
    original: i32,
    actual: i32,
    running: u8,
) -> i32 {
    if running > 1 {
        return -1;
    }
    let Some(rule) = recovery_rule(mode) else {
        return -1;
    };
    rule(original, actual, running)
}

#[no_mangle]
pub extern "C" fn spanky_ai_mutation_readback(
    mode: u32,
    original: i32,
    actual: i32,
    status: i32,
) -> i32 {
    match mode {
        0 => {
            if original == 3 && actual == 3 {
                0
            } else {
                1
            }
        }
        1 => {
            if actual == 4 {
                0
            } else {
                1
            }
        }
        2 => {
            if !matches!(original, 2 | 3) {
                1
            } else if status != 1 {
                2
            } else if actual != 3 {
                3
            } else {
                0
            }
        }
        _ => -1,
    }
}
