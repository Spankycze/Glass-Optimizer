//! Sensor-signal derivation: game phase, baseline freshness, confidence,
//! prediction, anomaly scoring and blocked-percentage text parsing.

use crate::ai_fan;
use crate::net_semantics::fold_unit;

use super::scalars::{clamp, deficit, max, min, spanky_ai_smart_confidence_telemetry};
use super::{Baseline, Input};

// None=0, Loading/Heavy=1, Gameplay=2, Menu/AFK=3, Light=4, Detected=5.
pub(super) fn game_phase(game: i32, load: f64, power: f64, clock: f64) -> i32 {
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

pub(super) fn baseline_fresh(b: &Baseline, now: i64) -> bool {
    b.updated != 0 && now >= b.updated && now - b.updated <= 6_000_000_000
}

pub(super) fn confidence(b: &Baseline, now: i64, hid: i32, temp: bool, power: bool) -> f64 {
    let sample = clamp(b.samples as f64 / 250.0 * 100.0, 0.0, 100.0);
    let fresh = baseline_fresh(b, now);
    spanky_ai_smart_confidence_telemetry(sample, hid, temp as i32, power as i32, fresh as i32)
}

pub(super) fn predict(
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
fn digit(u: u16) -> bool {
    const STARTS: [u16; 37] = [
        0x0030, 0x0660, 0x06f0, 0x07c0, 0x0966, 0x09e6, 0x0a66, 0x0ae6, 0x0b66, 0x0be6, 0x0c66,
        0x0ce6, 0x0d66, 0x0de6, 0x0e50, 0x0ed0, 0x0f20, 0x1040, 0x1090, 0x17e0, 0x1810, 0x1946,
        0x19d0, 0x1a80, 0x1a90, 0x1b50, 0x1bb0, 0x1c40, 0x1c50, 0xa620, 0xa8d0, 0xa900, 0xa9d0,
        0xa9f0, 0xaa50, 0xabf0, 0xff10,
    ];
    STARTS.iter().any(|&start| u >= start && u <= start + 9)
}
pub(super) unsafe fn text<'a>(ptr: *const u16, count: i32) -> &'a [u16] {
    if ptr.is_null() || count <= 0 {
        &[]
    } else {
        std::slice::from_raw_parts(ptr, count as usize)
    }
}
fn blocker_percent(s: &[u16]) -> Option<f64> {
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

pub(super) fn anomaly(
    i: &Input,
    temp: bool,
    power: bool,
    load: bool,
    blocker: &[u16],
    fresh: bool,
) -> f64 {
    let b = &i.baseline;
    let mut score = 0.0;
    if i.hid == 0 {
        score += 45.0;
    }
    if deficit(i.target, i.rpm) {
        score += min(35.0, (i.target as f64 - i.rpm - 220.0) / 8.0);
    }
    if fresh && b.samples >= 20 && temp && power && load {
        let expected =
            b.temp + max(0.0, i.power - b.power) * 0.18 + max(0.0, i.load - b.load) * 0.05;
        if i.temp > expected + 7.0 {
            score += min(35.0, (i.temp - expected - 7.0) * 3.5);
        }
        if i.load < b.load + 8.0 && i.power > b.power + 22.0 {
            score += min(20.0, (i.power - b.power - 22.0) * 0.8);
        }
    }
    if let Some(percent) = blocker_percent(blocker) {
        if percent >= 14.0 {
            score += 20.0;
        } else if percent >= 9.0 {
            score += 10.0;
        }
    }
    if temp && i.temp >= 78.0 {
        score += 25.0;
    } else if temp && i.temp >= 70.0 {
        score += 12.0;
    }
    clamp(score, 0.0, 100.0)
}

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
