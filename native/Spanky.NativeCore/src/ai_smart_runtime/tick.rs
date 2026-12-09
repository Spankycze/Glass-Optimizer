//! AI Smart runtime arithmetic/state machine. C# owns records, dictionaries and I/O.
//! ABI v1: repr(C), doubles/i64/i32 only, DateTime ticks (Kind ignored).
//! No fast-math/FMA; min/max propagate NaN like System.Math. Status -3 is
//! DateTime.AddMinutes(5) overflow, -1 invalid ABI, 0 success (unless boolean).

use super::*;

pub(crate) fn anomaly(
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
    let fresh_baseline = baseline_fresh(&i.baseline, i.now);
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
    o.phase = game_phase(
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
        fresh_baseline,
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
    o.predicted = predict(
        i.temp,
        i.power,
        i.load,
        s.trend,
        &i.baseline,
        fresh_baseline,
    );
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
            // A new model has no sample-derived confidence; allow two gated bootstrap samples.
            && ((0..2).contains(&i.baseline.samples) || o.confidence >= 0.6)
            && s.stable_samples >= 2,
    );
    // Reuse the existing fan policy with the already-computed phase code.
    o.bias = ai_fan::fan_bias(
        i.temp,
        o.predicted,
        i.power,
        i.load,
        s.trend,
        o.anomaly,
        o.phase,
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
