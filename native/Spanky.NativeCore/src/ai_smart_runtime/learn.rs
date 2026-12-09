//! AI Smart runtime arithmetic/state machine. C# owns records, dictionaries and I/O.
//! ABI v1: repr(C), doubles/i64/i32 only, DateTime ticks (Kind ignored).
//! No fast-math/FMA; min/max propagate NaN like System.Math. Status -3 is
//! DateTime.AddMinutes(5) overflow, -1 invalid ABI, 0 success (unless boolean).

use crate::net_semantics::fold_unit;

use super::*;

pub(crate) fn learn(b: Baseline, present: bool, sample: Baseline, global: bool) -> Baseline {
    if !present
        || (if global {
            b.samples == 0
        } else {
            b.samples <= 0
        })
    {
        return Baseline {
            samples: 1,
            rpm: if sample.rpm > 100.0 {
                sample.rpm
            } else {
                1620.0
            },
            clock: if sample.clock > 100.0 {
                sample.clock
            } else {
                2800.0
            },
            ..sample
        };
    }
    let alpha = if b.samples < 50 { 0.10 } else { 0.025 };
    Baseline {
        samples: 500000.min(b.samples.wrapping_add(1)),
        temp: ewma(b.temp, sample.temp, alpha),
        power: ewma(b.power, sample.power, alpha),
        load: ewma(b.load, sample.load, alpha),
        rpm: if sample.rpm > 100.0 {
            ewma(b.rpm, sample.rpm, alpha)
        } else {
            b.rpm
        },
        clock: if sample.clock > 100.0 {
            ewma(b.clock, sample.clock, alpha)
        } else {
            b.clock
        },
        updated: sample.updated,
        reserved: 0,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_smart_learn(
    current: *const Baseline,
    present: i32,
    sample: *const Baseline,
    result: *mut Baseline,
) {
    *result = learn(*current, present != 0, *sample, false);
}

// .NET `!(v > limit)` also admits NaN, so an unread sample falls back
// to the global baseline instead of poisoning the workload model.

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_smart_workload_key(ptr: *const u16, length: i32) -> i32 {
    let key = text(ptr, length);
    for (n, name) in ["Idle", "Background", "Interactive", "Game"]
        .iter()
        .enumerate()
    {
        if key.len() == name.len()
            && key
                .iter()
                .zip(name.bytes())
                .all(|(&a, b)| fold_unit(a) == fold_unit(b as u16))
        {
            return n as i32 + 1;
        }
    }
    0
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_smart_average_rpm(ptr: *const i32, length: i32) -> f64 {
    let mut average = 0.0;
    if ptr.is_null() || length <= 0 {
        return average;
    }
    if length <= 4096 {
        ai_fan::spanky_ai_fan_rpm_try_average_active(ptr, length as u32, &mut average);
        return average;
    }
    // The existing primitive caps its input at 4096; the original int[] helper
    // accepted all lengths. Reuse singleton reductions beyond that ABI limit
    // to retain exact integral sums (averaging chunk means loses precision).
    let mut sum = 0i64;
    let mut count = 0i32;
    for n in 0..length {
        if ai_fan::spanky_ai_fan_rpm_try_average_active(ptr.add(n as usize), 1, &mut average) == 1 {
            sum += average as i64;
            count += 1;
        }
    }
    if count == 0 {
        0.0
    } else {
        sum as f64 / count as f64
    }
}
