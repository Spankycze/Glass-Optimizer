//! AI Smart runtime arithmetic/state machine. C# owns records, dictionaries and I/O.
//! ABI v1: repr(C), doubles/i64/i32 only, DateTime ticks (Kind ignored).
//! No fast-math/FMA; min/max propagate NaN like System.Math. Status -3 is
//! DateTime.AddMinutes(5) overflow, -1 invalid ABI, 0 success (unless boolean).

use crate::net_semantics::{fold_unit, round_digits};
use crate::{ai_fan, ai_gates, ai_power};

const HALF_SECOND: i64 = 5_000_000;
const THIRTY_SECONDS: i64 = 300_000_000;
const FIVE_MINUTES: i64 = 3_000_000_000;
const MAX_DATE: i64 = 3_155_378_975_999_999_999;

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct Baseline {
    temp: f64,
    power: f64,
    load: f64,
    rpm: f64,
    clock: f64,
    updated: i64,
    samples: i32,
    reserved: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct State {
    previous_temp: f64,
    trend: f64,
    anomaly: f64,
    previous_ticks: i64,
    anomaly_ticks: i64,
    confidence_ticks: i64,
    previous_present: i32,
    anomaly_votes: i32,
    confidence_workload: i32,
    stable_samples: i32,
    previous_kind: i32,
    anomaly_kind: i32,
    confidence_kind: i32,
    reserved: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct Input {
    baseline: Baseline,
    now: i64,
    last_model_ticks: i64,
    temp: f64,
    power: f64,
    clock: f64,
    load: f64,
    rpm: f64,
    target: i32,
    workload: i32,
    last_model_workload: i32,
    enabled: i32,
    hid: i32,
    game: i32,
    idle: i32,
    reserved: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct Output {
    temp: f64,
    power: f64,
    clock: f64,
    load: f64,
    trend: f64,
    anomaly: f64,
    confidence: f64,
    predicted: f64,
    rounded_anomaly: f64,
    rounded_confidence: f64,
    rounded_predicted: f64,
    temperature_available: i32,
    phase: i32,
    mode: i32,
    bias: i32,
    performance: i32,
    idle: i32,
    learn: i32,
    reserved: i32,
}

fn min(a: f64, b: f64) -> f64 {
    if a.is_nan() || a < b || (a == b && a.is_sign_negative()) {
        a
    } else {
        b
    }
}
fn max(a: f64, b: f64) -> f64 {
    if a.is_nan() || a > b || (a == b && !a.is_sign_negative()) {
        a
    } else {
        b
    }
}
fn clamp(v: f64, lo: f64, hi: f64) -> f64 {
    if v < lo {
        lo
    } else if v > hi {
        hi
    } else {
        v
    }
}
fn ewma(current: f64, next: f64, alpha: f64) -> f64 {
    current + (next - current) * alpha
}
fn round_one(value: f64) -> f64 {
    if value.abs() >= 1e16 {
        value
    } else {
        round_digits(value, 1)
    }
}
fn deficit(target: i32, rpm: f64) -> bool {
    target >= 1000 && rpm > 100.0 && rpm < (target - 220) as f64
}
fn reset_confidence(s: &mut State) {
    s.confidence_workload = 0;
    s.stable_samples = 0;
    s.confidence_ticks = 0;
    s.confidence_kind = 0;
}
fn reset_trend(s: &mut State) {
    s.previous_present = 0;
    s.previous_temp = 0.0;
    s.previous_ticks = 0;
    s.previous_kind = 0;
    s.trend = 0.0;
}
fn reset_anomaly(s: &mut State) {
    s.anomaly = 0.0;
    s.anomaly_votes = 0;
    s.anomaly_ticks = 0;
    s.anomaly_kind = 0;
}

// None=0, Loading/Heavy=1, Gameplay=2, Menu/AFK=3, Light=4, Detected=5.
#[no_mangle]
pub extern "C" fn spanky_ai_smart_game_phase(game: i32, load: f64, power: f64, clock: f64) -> i32 {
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

#[no_mangle]
pub extern "C" fn spanky_ai_smart_trend(delta: f64, seconds: f64) -> f64 {
    if !delta.is_finite() || !seconds.is_finite() || seconds <= 0.0 {
        0.0
    } else {
        clamp(delta / seconds, -3.0, 3.0)
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_smart_confidence_telemetry(
    sample: f64,
    hid: i32,
    temp: i32,
    power: i32,
    fresh: i32,
) -> f64 {
    let mut c = clamp(sample, 0.0, 100.0);
    if hid == 0 {
        c *= 0.55;
    }
    if temp == 0 {
        c *= 0.25;
    }
    if power == 0 {
        c *= 0.85;
    }
    if fresh == 0 {
        c *= 0.8;
    }
    clamp(c, 0.0, 100.0)
}

#[no_mangle]
pub extern "C" fn spanky_ai_smart_confidence_stability(
    value: f64,
    workload: i32,
    samples: i32,
) -> f64 {
    let c = clamp(value, 0.0, 100.0);
    if workload == 4 {
        return c;
    }
    if workload == 0 {
        return c * 0.75;
    }
    let factor = match samples {
        i32::MIN..=0 => 0.65,
        1 => 0.78,
        2 => 0.90,
        _ => 1.0,
    };
    clamp(c * factor, 0.0, 100.0)
}

fn confidence(b: &Baseline, now: i64, hid: i32, temp: bool, power: bool) -> f64 {
    let sample = clamp(b.samples as f64 / 250.0 * 100.0, 0.0, 100.0);
    let fresh = b.updated != 0 && now >= b.updated && now - b.updated <= 6_000_000_000;
    spanky_ai_smart_confidence_telemetry(sample, hid, temp as i32, power as i32, fresh as i32)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_smart_confidence(
    b: *const Baseline,
    now: i64,
    hid: i32,
    temp: i32,
    power: i32,
) -> f64 {
    confidence(&*b, now, hid, temp != 0, power != 0)
}

fn predict(temp: f64, power: f64, load: f64, trend: f64, b: &Baseline) -> f64 {
    let mut push = 0.0;
    if b.samples >= 20 {
        push += max(0.0, power - b.power) * 0.035;
        push += max(0.0, load - b.load) * 0.008;
    }
    let projection = clamp(trend * 4.0, -2.5, 5.0);
    clamp(temp + projection + push, temp - 3.0, temp + 8.0)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_smart_predict(
    temp: f64,
    power: f64,
    load: f64,
    trend: f64,
    b: *const Baseline,
) -> f64 {
    predict(temp, power, load, trend, &*b)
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
unsafe fn text<'a>(ptr: *const u16, count: i32) -> &'a [u16] {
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

fn anomaly(i: &Input, temp: bool, power: bool, load: bool, blocker: &[u16]) -> f64 {
    let b = &i.baseline;
    let mut score = 0.0;
    if i.hid == 0 {
        score += 45.0;
    }
    if deficit(i.target, i.rpm) {
        score += min(35.0, (i.target as f64 - i.rpm - 220.0) / 8.0);
    }
    if b.samples >= 20 && temp && power && load {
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
pub unsafe extern "C" fn spanky_ai_smart_anomaly(
    i: *const Input,
    temp: i32,
    power: i32,
    load: i32,
    blocker: *const u16,
    length: i32,
) -> f64 {
    anomaly(&*i, temp != 0, power != 0, load != 0, text(blocker, length))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_smart_tick(
    state: *mut State,
    input: *const Input,
    output: *mut Output,
    state_size: u32,
    input_size: u32,
    output_size: u32,
    blocker: *const u16,
    blocker_length: i32,
) -> i32 {
    if state.is_null()
        || input.is_null()
        || output.is_null()
        || state_size as usize != std::mem::size_of::<State>()
        || input_size as usize != std::mem::size_of::<Input>()
        || output_size as usize != std::mem::size_of::<Output>()
    {
        return -1;
    }
    let s = &mut *state;
    let raw = &*input;
    let mut i = *raw;
    let mut o = Output::default();
    if i.enabled == 0 {
        reset_confidence(s);
        reset_trend(s); // Deliberately NOT anomaly history.
        o.predicted = if i.temp.is_finite() { i.temp } else { 0.0 };
        o.phase = if i.game != 0 { 5 } else { 0 };
        *output = o;
        return 0;
    }
    let temp_ok = i.temp > 5.0 && i.temp < 150.0;
    let power_ok = ai_power::spanky_ai_power_usable_power(i.power) != 0;
    let clock_ok = ai_power::spanky_ai_power_usable_clock(i.clock) != 0;
    let load_ok = i.load.is_finite() && (0.0..=100.0).contains(&i.load);
    if !temp_ok {
        i.temp = i.baseline.temp;
    }
    if !power_ok {
        i.power = i.baseline.power;
    }
    if !clock_ok {
        i.clock = i.baseline.clock;
    }
    if !load_ok {
        i.load = i.baseline.load;
    }
    if temp_ok {
        let gap = i.now - s.previous_ticks;
        let contiguous =
            s.previous_present != 0 && s.previous_ticks != 0 && (0..=THIRTY_SECONDS).contains(&gap);
        if !contiguous {
            s.trend = 0.0;
        }
        if !(contiguous && gap < HALF_SECOND) {
            let trend = if contiguous {
                spanky_ai_smart_trend(i.temp - s.previous_temp, gap as f64 / 10_000_000.0)
            } else {
                0.0
            };
            s.previous_temp = i.temp;
            s.previous_present = 1;
            s.previous_ticks = i.now;
            s.previous_kind = 1;
            s.trend = if s.trend == 0.0 {
                trend
            } else {
                s.trend * 0.72 + trend * 0.28
            };
        }
    } else {
        reset_trend(s);
    }
    o.phase = spanky_ai_smart_game_phase(
        i.game,
        if load_ok { i.load } else { 0.0 },
        if power_ok { i.power } else { 0.0 },
        if clock_ok { i.clock } else { 0.0 },
    );
    let raw_anomaly = anomaly(
        &i,
        temp_ok,
        power_ok,
        load_ok,
        text(blocker, blocker_length),
    );
    let gap = i.now - s.anomaly_ticks;
    let fan_healthy = i.rpm > 100.0 && (i.target < 1000 || i.rpm >= (i.target - 220) as f64);
    let evidence = i.hid != 0 && fan_healthy && temp_ok && power_ok && load_ok;
    let independent = evidence && (s.anomaly_ticks == 0 || !(0..HALF_SECOND).contains(&gap));
    if !evidence {
        reset_anomaly(s);
    }
    if independent {
        if s.anomaly_ticks != 0 && !(0..=THIRTY_SECONDS).contains(&gap) {
            reset_anomaly(s);
        }
        s.anomaly = if s.anomaly == 0.0 {
            raw_anomaly
        } else {
            s.anomaly * 0.70 + raw_anomaly * 0.30
        };
        s.anomaly_votes = if s.anomaly >= 65.0 {
            2.min(s.anomaly_votes.wrapping_add(1))
        } else {
            0.max(s.anomaly_votes.wrapping_sub(1))
        };
        s.anomaly_ticks = i.now;
        s.anomaly_kind = 1;
    }
    o.anomaly = if s.anomaly_votes >= 2 {
        max(s.anomaly, raw_anomaly)
    } else {
        min(s.anomaly, 64.0)
    };
    if i.hid == 0 || deficit(i.target, i.rpm) {
        o.anomaly = max(o.anomaly, raw_anomaly);
    }
    let mut c = confidence(&i.baseline, i.now, i.hid, temp_ok, power_ok);
    if !clock_ok {
        c *= 0.70;
    }
    if !load_ok {
        c *= 0.70;
    }
    if deficit(i.target, i.rpm) {
        c *= 0.70;
    }
    if i.rpm <= 100.0 {
        c *= 0.70;
    }
    let untrusted = i.hid == 0
        || i.rpm <= 100.0
        || (i.target >= 1000 && i.rpm < (i.target - 220) as f64)
        || !temp_ok
        || !power_ok
        || !clock_ok
        || !load_ok;
    if i.workload == 0 || untrusted {
        reset_confidence(s);
    } else if i.workload == s.confidence_workload {
        let gap = i.now - s.confidence_ticks;
        if s.confidence_ticks == 0 || !(0..=THIRTY_SECONDS).contains(&gap) {
            s.stable_samples = 0;
            s.confidence_ticks = i.now;
            s.confidence_kind = 1;
        } else if gap >= HALF_SECOND {
            s.stable_samples = 5.min(s.stable_samples.wrapping_add(1));
            s.confidence_ticks = i.now;
            s.confidence_kind = 1;
        }
    } else {
        s.confidence_workload = i.workload;
        s.stable_samples = 0;
        s.confidence_ticks = i.now;
        s.confidence_kind = 1;
    }
    o.confidence = spanky_ai_smart_confidence_stability(c, i.workload, s.stable_samples);
    o.predicted = predict(i.temp, i.power, i.load, s.trend, &i.baseline);
    let due = ai_gates::spanky_ai_smart_learning_due(
        0,
        1,
        i.last_model_ticks,
        i.last_model_workload,
        i.workload,
        i.now,
    ) != 0;
    o.learn = i32::from(
        due && i.workload != 0
            && evidence
            && clock_ok
            && raw_anomaly < 60.0
            && o.anomaly < 60.0
            && s.anomaly_votes == 0
            && s.trend <= 0.5
            && o.predicted < 75.0
            && i.temp < 75.0
            && (o.predicted - i.temp).abs() < 10.0
            && o.confidence >= 0.6
            && s.stable_samples >= 2,
    );
    // Reuse the existing fan export; no second copy of its thermal policy.
    let phase = match o.phase {
        1 => "Loading/Heavy",
        2 => "Gameplay",
        3 => "Menu/AFK",
        4 => "Light",
        _ => "None",
    };
    let mut phase_utf16 = [0u16; 14];
    for (dest, c) in phase_utf16.iter_mut().zip(phase.encode_utf16()) {
        *dest = c;
    }
    o.bias = ai_fan::spanky_ai_fan_bias_compute(
        i.temp,
        o.predicted,
        i.power,
        i.load,
        s.trend,
        o.anomaly,
        phase_utf16.as_ptr(),
        o.confidence,
        i.workload,
    );
    if untrusted {
        o.bias = o.bias.max(0);
    }
    o.performance = i32::from(
        untrusted
            || ai_power::spanky_ai_power_has_performance_demand(
                i.game as u8,
                if load_ok { i.load } else { raw.load },
                if power_ok { i.power } else { f64::NAN },
                if clock_ok { raw.clock } else { f64::NAN },
                o.anomaly,
                i.workload,
                o.confidence,
            ) != 0,
    );
    o.idle = i32::from(
        i.hid != 0
            && o.performance == 0
            && temp_ok
            && power_ok
            && clock_ok
            && load_ok
            && i.rpm > 100.0
            && i.temp < 68.0
            && o.predicted < 70.0
            && i.game == 0
            && i.idle != 0
            && o.anomaly < 35.0
            && i.load <= 8.0
            && i.power > 0.0
            && i.power <= max(45.0, i.baseline.power * 0.82),
    );
    // OFF=0, SensorFallback=1, Performance=2, Idle=3, Watch=4,
    // BackgroundEfficient=5, Adaptive=6.
    o.mode = if !temp_ok {
        1
    } else if o.performance != 0 {
        2
    } else if o.idle != 0 {
        3
    } else if o.anomaly >= 55.0 {
        4
    } else if i.workload == 2 {
        5
    } else {
        6
    };
    o.temp = i.temp;
    o.power = i.power;
    o.load = i.load;
    o.clock = i.clock;
    o.trend = s.trend;
    o.temperature_available = temp_ok as i32;
    o.rounded_anomaly = round_one(o.anomaly);
    o.rounded_confidence = round_one(o.confidence);
    o.rounded_predicted = round_one(o.predicted);
    *output = o;
    0
}

#[no_mangle]
pub extern "C" fn spanky_ai_smart_adjust_target(
    base: i32,
    enabled: i32,
    bias: i32,
    anomaly: f64,
    maximum: i32,
) -> i32 {
    let mut target = base as i64;
    if enabled != 0 {
        target += bias as i64;
        if anomaly >= 85.0 {
            target = target.max(1950);
        }
    }
    target.clamp(1620, maximum as i64) as i32
}

// Action codes: 0=no change; 1..5 faults; 6..8 recoveries; 9..10 advisory.
#[no_mangle]
pub extern "C" fn spanky_ai_smart_action(
    anomaly: f64,
    bias: i32,
    hid: i32,
    temp: i32,
    rpm: f64,
    target: i32,
    phase: i32,
    last: i32,
    last_ticks: i64,
    now: i64,
) -> i32 {
    let safety = if hid == 0 {
        1
    } else if temp == 0 {
        2
    } else if target >= 1000 && rpm <= 100.0 {
        3
    } else if deficit(target, rpm) {
        4
    } else if anomaly >= 75.0 {
        5
    } else {
        0
    };
    if safety != 0 && last != safety {
        return safety;
    }
    if safety == 0 {
        if last == 1 {
            return 6;
        }
        if last == 2 {
            return 7;
        }
        if rpm > 100.0 && (last == 3 || last == 4) {
            return 8;
        }
    }
    if now >= last_ticks && now - last_ticks < 200_000_000 {
        return 0;
    }
    if safety != 0 {
        safety
    } else if bias >= 150 {
        9
    } else if phase == 1 {
        10
    } else {
        0
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_smart_log_due(
    action: *const u16,
    action_len: i32,
    last: *const u16,
    last_len: i32,
    last_ticks: i64,
    now: i64,
) -> i32 {
    let equal =
        action.is_null() == last.is_null() && text(action, action_len) == text(last, last_len);
    i32::from(!equal || now < last_ticks || now - last_ticks >= 1_200_000_000)
}

#[no_mangle]
pub extern "C" fn spanky_ai_smart_baseline_eligible(samples: i32, updated: i64, now: i64) -> i32 {
    i32::from(samples >= 20 && updated != 0 && now >= updated && now - updated <= 6_048_000_000_000)
}

fn learn(b: Baseline, present: bool, sample: Baseline, global: bool) -> Baseline {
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
fn not_above(v: f64, limit: f64) -> bool {
    v.partial_cmp(&limit).is_none_or(|order| order.is_le())
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_smart_model_update(
    global: *mut Baseline,
    workload: *mut Baseline,
    workload_present: i32,
    sample: *const Baseline,
) {
    *global = learn(*global, true, *sample, true);
    let mut s = *sample;
    if not_above(s.rpm, 100.0) {
        s.rpm = (*global).rpm;
    }
    if not_above(s.clock, 100.0) {
        s.clock = (*global).clock;
    }
    *workload = learn(*workload, workload_present != 0, s, false);
}

#[no_mangle]
pub extern "C" fn spanky_ai_smart_ewma(current: f64, next: f64, alpha: f64) -> f64 {
    ewma(current, next, alpha)
}

fn safe(v: f64, lo: f64, hi: f64, fallback: f64) -> f64 {
    if v.is_finite() && v >= lo && v <= hi {
        v
    } else {
        fallback
    }
}
fn valid(v: f64, lo: f64, hi: f64) -> bool {
    v.is_finite() && v >= lo && v <= hi
}

// Global: 1=accepted; workload: 0=drop, 1=accepted. -3 only at the exact
// short-circuit point where original now.AddMinutes(5) was evaluated.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_smart_sanitize(
    b: *mut Baseline,
    workload: i32,
    present: i32,
    now: i64,
) -> i32 {
    let b = &mut *b;
    if workload != 0 && (present == 0 || b.samples <= 0 || b.updated == 0) {
        return 0;
    }
    if b.updated != 0 {
        if now > MAX_DATE - FIVE_MINUTES {
            return -3;
        }
        if b.updated > now + FIVE_MINUTES {
            if workload != 0 {
                return 0;
            }
            b.updated = 0;
        }
    }
    if workload != 0 {
        if !valid(b.temp, 5.0, 120.0)
            || !valid(b.power, 0.0, 300.0)
            || !valid(b.load, 0.0, 100.0)
            || !valid(b.rpm, 0.0, 5000.0)
            || !valid(b.clock, 100.0, 8000.0)
        {
            return 0;
        }
        b.samples = b.samples.clamp(1, 500000);
    } else {
        b.samples = b.samples.clamp(0, 500000);
        b.temp = safe(b.temp, 5.0, 120.0, 55.0);
        b.power = safe(b.power, 0.0, 300.0, 55.0);
        b.load = safe(b.load, 0.0, 100.0, 20.0);
        b.rpm = safe(b.rpm, 0.0, 5000.0, 1620.0);
        b.clock = safe(b.clock, 100.0, 8000.0, 2800.0);
    }
    1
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
