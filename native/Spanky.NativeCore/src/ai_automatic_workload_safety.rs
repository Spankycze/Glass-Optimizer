use std::panic::catch_unwind;

const OP_MAINTENANCE_INTERVAL_SECONDS: i32 = 1;
const OP_CAN_UPLOAD_OWN_CLOUD_PROFILE: i32 = 2;

const STATE_OTHER: i32 = 0;
const STATE_NORMAL: i32 = 1;
const STATE_PRESSURE: i32 = 2;
const STATE_GAMING: i32 = 3;
const STATE_UNKNOWN: i32 = 4;
const STATE_ABSENT: i32 = -1;

fn flag(value: i32) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn state(value: i32) -> Option<i32> {
    match value {
        STATE_ABSENT..=STATE_UNKNOWN => Some(value),
        _ => None,
    }
}

fn smoothness(present: i32, fresh: i32, state_value: i32) -> Option<(bool, bool, i32)> {
    let present = flag(present)?;
    let fresh = flag(fresh)?;
    let state = state(state_value)?;
    if (!present && (fresh || state != STATE_ABSENT)) || (present && state == STATE_ABSENT) {
        return None;
    }
    Some((present, fresh, state))
}

fn dispatch(operation: i32, a: i32, b: i32, c: i32, d: i32, e: i32) -> Option<i32> {
    match operation {
        OP_MAINTENANCE_INTERVAL_SECONDS => {
            let (_, fresh, smooth_state) = smoothness(b, c, d)?;
            if e != 0 {
                return None;
            }
            let seconds = a.clamp(45, 240);
            Some(if !fresh {
                seconds.max(180)
            } else {
                match smooth_state {
                    STATE_PRESSURE => seconds.max(240),
                    STATE_GAMING | STATE_UNKNOWN => seconds.max(180),
                    STATE_OTHER | STATE_NORMAL => seconds,
                    _ => return None,
                }
            })
        }
        OP_CAN_UPLOAD_OWN_CLOUD_PROFILE => {
            let background_allowed = flag(a)?;
            let (present, fresh, smooth_state) = smoothness(b, c, d)?;
            let game_active = flag(e)?;
            Some(i32::from(
                background_allowed
                    && present
                    && fresh
                    && smooth_state == STATE_NORMAL
                    && !game_active,
            ))
        }
        _ => None,
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_automatic_workload_safety(
    operation: i32,
    a: i32,
    b: i32,
    c: i32,
    d: i32,
    e: i32,
) -> i32 {
    catch_unwind(|| dispatch(operation, a, b, c, d, e).unwrap_or(-1)).unwrap_or(-1)
}
