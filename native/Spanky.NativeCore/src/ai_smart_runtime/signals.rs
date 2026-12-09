//! AI Smart runtime arithmetic/state machine. C# owns records, dictionaries and I/O.
//! ABI v1: repr(C), doubles/i64/i32 only, DateTime ticks (Kind ignored).
//! No fast-math/FMA; min/max propagate NaN like System.Math. Status -3 is
//! DateTime.AddMinutes(5) overflow, -1 invalid ABI, 0 success (unless boolean).

use super::*;

pub(crate) fn game_phase(game: i32, load: f64, power: f64, clock: f64) -> i32 {
    if game == 0 {
        0
    } else if load >= 55.0 || power >= 82.0 {
        1
    } else if load >= 25.0 || power >= 55.0 || clock >= 3300.0 {
        2
    } else if load <= 18.0 && power <= 48.0 {
        3
    } else {
        4
    }
}

pub(crate) fn baseline_fresh(b: &Baseline, now: i64) -> bool {
    b.updated != 0 && now >= b.updated && now - b.updated <= 6_000_000_000
}

pub(crate) fn confidence(b: &Baseline, now: i64, hid: i32, temp: bool, power: bool) -> f64 {
    let sample = clamp(b.samples as f64 / 250.0 * 100.0, 0.0, 100.0);
    let fresh = baseline_fresh(b, now);
    spanky_ai_smart_confidence_telemetry(sample, hid, temp as i32, power as i32, fresh as i32)
}

pub(crate) fn predict(
    temp: f64,
    power: f64,
    load: f64,
    trend: f64,
    b: &Baseline,
    fresh: bool,
) -> f64 {
    let mut push = 0.0;
    if fresh && b.samples >= 20 {
        push += max(0.0, power - b.power) * 0.035;
        push += max(0.0, load - b.load) * 0.008;
    }
    let projection = clamp(trend * 4.0, -2.5, 5.0);
    clamp(temp + projection + push, temp - 3.0, temp + 8.0)
}

// char.IsDigit(char), not char.IsNumber: all BMP Nd ranges. Surrogates do
// not combine here. Scanned Unicode digits must make invariant Float fail,
// rather than becoming a delimiter allowing a misleading ASCII suffix.

pub(crate) fn digit(u: u16) -> bool {
    const STARTS: [u16; 37] = [
        0x0030, 0x0660, 0x06f0, 0x07c0, 0x0966, 0x09e6, 0x0a66, 0x0ae6, 0x0b66, 0x0be6, 0x0c66,
        0x0ce6, 0x0d66, 0x0de6, 0x0e50, 0x0ed0, 0x0f20, 0x1040, 0x1090, 0x17e0, 0x1810, 0x1946,
        0x19d0, 0x1a80, 0x1a90, 0x1b50, 0x1bb0, 0x1c40, 0x1c50, 0xa620, 0xa8d0, 0xa900, 0xa9d0,
        0xa9f0, 0xaa50, 0xabf0, 0xff10,
    ];
    STARTS.iter().any(|&start| u >= start && u <= start + 9)
}
pub(crate) unsafe fn text<'a>(ptr: *const u16, count: i32) -> &'a [u16] {
    if ptr.is_null() || count <= 0 {
        &[]
    } else {
        std::slice::from_raw_parts(ptr, count as usize)
    }
}

pub(crate) fn blocker_percent(s: &[u16]) -> Option<f64> {
    let pct = s.iter().rposition(|&c| c == 37)?;
    if pct == 0 {
        return None;
    }
    let mut start = pct;
    while start > 0 && (digit(s[start - 1]) || s[start - 1] == 46 || s[start - 1] == 44) {
        start -= 1;
    }
    let digits = &s[start..pct];
    let mut points = 0;
    let mut numbers = 0;
    for &c in digits {
        if (48..=57).contains(&c) {
            numbers += 1;
        } else if c == 44 || c == 46 {
            points += 1;
        } else {
            return None;
        }
    }
    if numbers == 0 || points > 1 {
        return None;
    }
    let mut stack = [0u8; 64];
    let mut heap;
    let buffer = if digits.len() <= stack.len() {
        &mut stack[..digits.len()]
    } else {
        heap = vec![0u8; digits.len()];
        &mut heap[..]
    };
    for (dest, &c) in buffer.iter_mut().zip(digits) {
        *dest = if c == 44 { b'.' } else { c as u8 };
    }
    // Grammar is already restricted to ASCII decimal digits and one dot.
    std::str::from_utf8(buffer).ok()?.parse::<f64>().ok()
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_smart_blocker(
    ptr: *const u16,
    count: i32,
    value: *mut f64,
) -> i32 {
    if value.is_null() {
        return -1;
    }
    *value = 0.0;
    if let Some(v) = blocker_percent(text(ptr, count)) {
        *value = v;
        1
    } else {
        0
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_smart_baseline_eligible(samples: i32, updated: i64, now: i64) -> i32 {
    i32::from(samples >= 20 && updated != 0 && now >= updated && now - updated <= 6_048_000_000_000)
}

#[no_mangle]
pub extern "C" fn spanky_ai_smart_persist_due(
    dirty: i32,
    failure: i64,
    last: i64,
    workload: i32,
    now: i64,
    force: i32,
) -> i32 {
    if dirty == 0 {
        return 0;
    }
    if failure != 0 {
        let elapsed = now - failure;
        return i32::from(!(0..THIRTY_SECONDS).contains(&elapsed));
    }
    i32::from(
        force != 0
            || ai_gates::spanky_ai_smart_learning_due(1, 1, last, workload, workload, now) != 0,
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_smart_direction(trend: f64) -> i32 {
    if trend >= 0.7 {
        1
    } else if trend >= 0.2 {
        2
    } else if trend <= -0.5 {
        3
    } else {
        0
    }
}
