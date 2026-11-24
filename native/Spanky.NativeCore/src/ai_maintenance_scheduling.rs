use std::mem::align_of;
use std::panic::catch_unwind;

const ACTIVE_OBSERVATION_FLAGS: u32 = 0x0f;
const SCOPE_FLAGS: u32 = 0x07;

fn active_observation(flags: u32, cpu_load_percent: f64) -> Option<i32> {
    if flags & !ACTIVE_OBSERVATION_FLAGS != 0 {
        return None;
    }
    if flags & 1 == 0 {
        return Some(0);
    }
    if flags & 2 == 0 || !cpu_load_percent.is_finite() || !(0.0..=100.0).contains(&cpu_load_percent)
    {
        return Some(1);
    }
    if flags & 4 != 0 {
        return Some(2);
    }
    if flags & 8 == 0 {
        return Some(3);
    }
    if cpu_load_percent >= 70.0 {
        return Some(4);
    }
    if cpu_load_percent <= 8.0 {
        return Some(5);
    }
    if cpu_load_percent <= 20.0 {
        return Some(6);
    }
    if cpu_load_percent <= 50.0 {
        return Some(7);
    }
    Some(8)
}

fn scope_decision(flags: u32) -> Option<i32> {
    if flags & !SCOPE_FLAGS != 0 {
        return None;
    }
    let run = flags & 0x03 != 0;
    let quiet = flags & 0x04 != 0;
    Some(i32::from(run) | (i32::from(quiet) << 1))
}

fn kind_index(cycle: i32, offset: i32) -> i32 {
    let start = (cycle as u32 % 3) as i32;
    let mut index = start + offset.rem_euclid(3);
    if index >= 3 {
        index -= 3;
    }
    index
}

#[no_mangle]
pub extern "C" fn spanky_ai_active_observation(flags: u32, cpu_load_percent: f64) -> i32 {
    catch_unwind(|| active_observation(flags, cpu_load_percent).unwrap_or(-1)).unwrap_or(-1)
}

/// # Safety
/// `selected_ticks` must be null or point to writable, aligned storage for one `i64`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_discovery_cadence(
    flags: u32,
    usual_ticks: i64,
    read_only_ticks: i64,
    selected_ticks: *mut i64,
) -> i32 {
    catch_unwind(|| {
        if flags & !1 != 0
            || selected_ticks.is_null()
            || !(selected_ticks as usize).is_multiple_of(align_of::<i64>())
        {
            return 0;
        }
        // SAFETY: the caller guarantees live writable storage for one aligned i64.
        unsafe {
            *selected_ticks = if flags & 1 != 0 {
                usual_ticks
            } else {
                read_only_ticks
            };
        }
        1
    })
    .unwrap_or(0)
}

#[no_mangle]
pub extern "C" fn spanky_ai_scope_decision(flags: u32) -> i32 {
    catch_unwind(|| scope_decision(flags).unwrap_or(-1)).unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_next_cycle(cycle: i32) -> i32 {
    catch_unwind(|| cycle.wrapping_add(1)).unwrap_or(0)
}

#[no_mangle]
pub extern "C" fn spanky_ai_kind_index(cycle: i32, offset: i32) -> i32 {
    catch_unwind(|| kind_index(cycle, offset)).unwrap_or(-1)
}
