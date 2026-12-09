//! Recovery readback, create-intent and service wake-up decisions for the AI
//! journal FFI.

use super::evidence::{eq, evidence, text, whitespace, JournalEvidence};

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
    match mode {
        0 => {
            if !matches!(original, 2 | 3) || (actual != original && (original != 2 || actual != 3))
            {
                0
            } else if running != 0 && actual == original {
                1
            } else {
                2
            }
        }
        1 => {
            if original != 3 {
                0
            } else if actual == 3 {
                1
            } else if actual == 4 {
                2
            } else {
                0
            }
        }
        2 => {
            if original != 1 {
                0
            } else if actual == 1 {
                1
            } else if actual == 0 {
                2
            } else {
                -1
            }
        }
        _ => -1,
    }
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

#[no_mangle]
pub extern "C" fn spanky_ai_service_wakeup(mode: u32, original: i32, live: i32) -> i32 {
    let owned = matches!(original, 2 | 3) && live == 3;
    match mode {
        0 => i32::from(owned),
        1 => {
            if owned {
                1
            } else if matches!(original, 2 | 3) && live == original {
                2
            } else {
                0
            }
        }
        2 => i32::from(owned && original != live),
        _ => -1,
    }
}
