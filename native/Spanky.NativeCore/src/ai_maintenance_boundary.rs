use std::panic::catch_unwind;

const MAXIMUM_QUIET_LOAD_PERCENT: f64 = 5.0;

struct BoundaryInputs {
    present: u8,
    interrupted_recovery_pending: u8,
    smoothness_still_safe: u8,
    status_fresh: u8,
    now_kind: u8,
    game_active: u8,
    real_idle: u8,
    updated_kind: u8,
    load_percent: f64,
    workload: i32,
}

fn flag(value: u8) -> Option<u8> {
    (value <= 1).then_some(value)
}

fn maintenance_boundary(input: BoundaryInputs) -> Option<i32> {
    let present = flag(input.present)?;
    let interrupted_recovery_pending = flag(input.interrupted_recovery_pending)?;
    let smoothness_still_safe = flag(input.smoothness_still_safe)?;
    let status_fresh = flag(input.status_fresh)?;
    let game_active = flag(input.game_active)?;
    let real_idle = flag(input.real_idle)?;
    if input.now_kind > 2 || input.updated_kind > 2 {
        return None;
    }
    if present == 0 {
        return Some(0);
    }
    let workload_flags = crate::ai_decision::spanky_ai_workload_flags(input.workload);
    if workload_flags < 0 {
        return None;
    }
    Some(i32::from(
        interrupted_recovery_pending == 0
            && smoothness_still_safe != 0
            && status_fresh != 0
            && input.now_kind == 1
            && game_active == 0
            && real_idle != 0
            && input.updated_kind == 1
            && input.load_percent.is_finite()
            && (0.0..=MAXIMUM_QUIET_LOAD_PERCENT).contains(&input.load_percent)
            && workload_flags & 2 != 0,
    ))
}

#[no_mangle]
pub extern "C" fn spanky_ai_maintenance_boundary(
    present: u8,
    interrupted_recovery_pending: u8,
    smoothness_still_safe: u8,
    status_fresh: u8,
    now_kind: u8,
    game_active: u8,
    real_idle: u8,
    updated_kind: u8,
    load_percent: f64,
    workload: i32,
) -> i32 {
    catch_unwind(|| {
        maintenance_boundary(BoundaryInputs {
            present,
            interrupted_recovery_pending,
            smoothness_still_safe,
            status_fresh,
            now_kind,
            game_active,
            real_idle,
            updated_kind,
            load_percent,
            workload,
        })
        .unwrap_or(-1)
    })
    .unwrap_or(-1)
}
