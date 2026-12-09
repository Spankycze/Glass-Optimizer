//! AI Power Engine decision core (NativeCore-only, fail-closed).
//!
//! Pure telemetry-validity, idle-admission, performance-demand, transition-vote
//! and anti-oscillation hysteresis logic ported 1:1 from the managed policies.
//! Telemetry acquisition and the stateful FanAgent dwell clock stay in C#.
//! Nullable optional sensors cross the ABI as NaN == null. AiWorkloadClass is
//! Unknown=0, Idle=1, Background=2, Interactive=3, Game=4. DateTime crosses as
//! ticks(i64) + kind(u8: 0 Unspecified, 1 Utc, 2 Local); DateTime equality
//! compares ticks only, so `!= default` is `ticks != 0`.

// AiWorkloadClass
const WL_IDLE: i32 = 1;
const WL_BACKGROUND: i32 = 2;
const WL_INTERACTIVE: i32 = 3;
const WL_GAME: i32 = 4;

// TimeSpan dwell limits in 100ns ticks.
const MINIMUM_PERFORMANCE_DWELL_TICKS: i64 = 180_000_000;
const BALANCED_RECOVERY_DWELL_TICKS: i64 = 250_000_000;
const IDLE_REENTRY_DWELL_TICKS: i64 = 300_000_000;

fn usable_power(watts: f64) -> bool {
    watts.is_finite() && (0.0..=1000.0).contains(&watts)
}

fn usable_clock(mhz: f64) -> bool {
    mhz.is_finite() && mhz > 0.0 && mhz <= 10000.0
}

fn usable_confidence(value: f64) -> bool {
    value.is_finite() && (0.0..=100.0).contains(&value)
}

fn usable_anomaly(value: f64) -> bool {
    value.is_finite() && (0.0..=100.0).contains(&value)
}

fn usable_predicted_temperature(value: f64) -> bool {
    value.is_finite() && (-10.0..=125.0).contains(&value)
}

fn usable_cpu_temperature(value: f64) -> bool {
    value.is_finite() && (-10.0..=125.0).contains(&value)
}

fn conservative(workload: i32) -> bool {
    workload == WL_BACKGROUND || workload == WL_IDLE
}

// Both endpoints must be Utc, the start must be non-default (ticks != 0) and
// the elapsed ticks must be non-negative and strictly below the dwell limit.
fn during(last_ticks: i64, last_kind: u8, now_ticks: i64, now_kind: u8, limit_ticks: i64) -> bool {
    last_kind == 1
        && now_kind == 1
        && last_ticks != 0
        && now_ticks >= last_ticks
        && now_ticks - last_ticks < limit_ticks
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_usable_power(watts: f64) -> i32 {
    i32::from(usable_power(watts))
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_usable_clock(mhz: f64) -> i32 {
    i32::from(usable_clock(mhz))
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_usable_confidence(value: f64) -> i32 {
    i32::from(usable_confidence(value))
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_usable_anomaly(value: f64) -> i32 {
    i32::from(usable_anomaly(value))
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_usable_predicted_temperature(value: f64) -> i32 {
    i32::from(usable_predicted_temperature(value))
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_usable_cpu_temperature(value: f64) -> i32 {
    i32::from(usable_cpu_temperature(value))
}

#[no_mangle]
pub extern "C" fn spanky_ai_adaptive_idle_is_real(cpu_percent: f64, user_input_idle: u8) -> i32 {
    i32::from(
        user_input_idle != 0 && cpu_percent.is_finite() && (0.0..=10.0).contains(&cpu_percent),
    )
}

fn idle_allows_suggested(
    prefer_idle: u8,
    workload: i32,
    confidence: f64,
    anomaly_score: f64,
    load_percent: f64,
    package_power_present: u8,
    package_power_w: f64,
) -> bool {
    if prefer_idle == 0
        || (workload != WL_IDLE && workload != WL_BACKGROUND)
        || !confidence.is_finite()
        || confidence < 70.0
        || confidence > 100.0
        || !anomaly_score.is_finite()
        || anomaly_score < 0.0
        || anomaly_score >= 35.0
        || !load_percent.is_finite()
        || load_percent < 0.0
        || load_percent > 15.0
    {
        return false;
    }
    // An absent package sensor (present=0) is normal on many platforms. A
    // present-but-corrupt (NaN/Infinity) or measured high package power is not
    // evidence of idle. Presence is explicit because a NaN-valued nullable is
    // distinct from null in the managed `is double power` pattern.
    if package_power_present != 0
        && (!package_power_w.is_finite() || package_power_w < 0.0 || package_power_w > 55.0)
    {
        return false;
    }
    true
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_has_performance_demand(
    game_active: u8,
    load_percent: f64,
    package_power_w: f64,
    clock_mhz: f64,
    anomaly_score: f64,
    workload: i32,
    confidence: f64,
) -> i32 {
    // An invalid CPU sample cannot justify an economical plan; retain performance.
    if !load_percent.is_finite() || load_percent < 0.0 || load_percent > 100.0 {
        return 1;
    }
    let load = load_percent;
    if game_active != 0 || workload == WL_GAME {
        return 1;
    }
    let cons = conservative(workload);
    let load_threshold = if cons {
        68.0
    } else if workload == WL_INTERACTIVE {
        40.0
    } else {
        45.0
    };
    let power_threshold = if cons { 88.0 } else { 75.0 };
    let clock_threshold = if cons { 4000.0 } else { 3600.0 };
    let supporting_load = if cons { 40.0 } else { 25.0 };

    if load >= load_threshold {
        return 1;
    }
    if usable_power(package_power_w)
        && package_power_w >= power_threshold
        && load >= supporting_load
    {
        return 1;
    }
    if usable_clock(clock_mhz) && clock_mhz >= clock_threshold && load >= supporting_load {
        return 1;
    }
    if !cons
        && usable_confidence(confidence)
        && usable_anomaly(anomaly_score)
        && confidence >= 60.0
        && anomaly_score >= 75.0
        && load >= 50.0
    {
        return 1;
    }
    0
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_should_thermal_guard(
    game_active: u8,
    predicted_temp10s: f64,
    load_percent: f64,
    confidence: f64,
) -> i32 {
    if game_active != 0
        || !usable_confidence(confidence)
        || confidence < 55.0
        || !usable_predicted_temperature(predicted_temp10s)
        || !load_percent.is_finite()
        || load_percent < 0.0
        || load_percent > 100.0
    {
        return 0;
    }
    let load = load_percent.clamp(0.0, 100.0);
    i32::from(predicted_temp10s >= 78.0 && load < 60.0)
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_fallback_interactive_vote_gain(
    workload: i32,
    cpu_load_percent: f64,
) -> i32 {
    if workload == WL_INTERACTIVE
        && cpu_load_percent.is_finite()
        && (60.0..=100.0).contains(&cpu_load_percent)
    {
        2
    } else {
        1
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_performance_vote_gain(
    performance_signal: u8,
    workload: i32,
    confidence: f64,
    load_percent: f64,
    package_power_w: f64,
) -> i32 {
    if performance_signal == 0 {
        return 0;
    }
    // Missing load telemetry must not delay an already signaled request.
    if !load_percent.is_finite() || load_percent < 0.0 || load_percent > 100.0 {
        return 3;
    }
    let load = load_percent;
    let conf = if confidence.is_finite() {
        confidence.clamp(0.0, 100.0)
    } else {
        0.0
    };
    if workload == WL_GAME {
        return 3;
    }
    let urgent_measured_demand =
        load >= 75.0 || (usable_power(package_power_w) && package_power_w >= 100.0 && load >= 35.0);
    if urgent_measured_demand {
        return 3;
    }
    if workload == WL_INTERACTIVE && load >= 60.0 {
        return 2;
    }
    if workload == WL_INTERACTIVE {
        if conf >= 60.0 {
            2
        } else {
            1
        }
    } else {
        1
    }
}

fn hysteresis_allow_idle_entry(
    real_idle: u8,
    ai_suggested_idle: u8,
    user_input_idle: u8,
    last_idle_exit_ticks: i64,
    last_idle_exit_kind: u8,
    now_ticks: i64,
    now_kind: u8,
) -> bool {
    let admitted = real_idle != 0 || (ai_suggested_idle != 0 && user_input_idle != 0);
    let held = during(
        last_idle_exit_ticks,
        last_idle_exit_kind,
        now_ticks,
        now_kind,
        IDLE_REENTRY_DWELL_TICKS,
    );
    admitted && !held
}

fn hysteresis_hold_performance(
    last_change_ticks: i64,
    last_change_kind: u8,
    now_ticks: i64,
    now_kind: u8,
    cpu_percent: f64,
    real_idle: u8,
) -> bool {
    real_idle == 0
        && cpu_percent.is_finite()
        && (20.0..=100.0).contains(&cpu_percent)
        && during(
            last_change_ticks,
            last_change_kind,
            now_ticks,
            now_kind,
            MINIMUM_PERFORMANCE_DWELL_TICKS,
        )
}

struct TransitionWindow {
    last_ticks: i64,
    last_kind: u8,
    now_ticks: i64,
    now_kind: u8,
}

fn hysteresis_hold_balanced(
    window: TransitionWindow,
    cpu_percent: f64,
    raw_cpu_percent: f64,
    game_active: u8,
    urgent_performance: u8,
) -> bool {
    game_active == 0
        && urgent_performance == 0
        && cpu_percent.is_finite()
        && (0.0..60.0).contains(&cpu_percent)
        && raw_cpu_percent.is_finite()
        && (0.0..60.0).contains(&raw_cpu_percent)
        && during(
            window.last_ticks,
            window.last_kind,
            window.now_ticks,
            window.now_kind,
            BALANCED_RECOVERY_DWELL_TICKS,
        )
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_status_fresh(
    present: u8,
    updated: i64,
    updated_kind: u8,
    now: i64,
    now_kind: u8,
    maximum_age: i64,
) -> i32 {
    if present == 0 || updated == 0 || updated_kind != 1 || now_kind != 1 {
        return 0;
    }
    const MAX_DATE: i64 = 3_155_378_975_999_999_999;
    if !(0..=MAX_DATE).contains(&updated) || !(0..=MAX_DATE).contains(&now) {
        return -1;
    }
    if now > MAX_DATE - 50_000_000 {
        return -3;
    }
    i32::from(updated <= now + 50_000_000 && now >= updated && now - updated <= maximum_age)
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_status_write_due(changed: u8, last: i64, now: i64) -> i32 {
    i32::from(changed != 0 || now < last || now as i128 - last as i128 >= 50_000_000)
}

#[repr(C)]
pub struct PowerModeInput {
    load: f64,
    raw_load: f64,
    package_power: f64,
    clock: f64,
    predicted_temperature: f64,
    confidence: f64,
    anomaly: f64,
    last_idle_exit_ticks: i64,
    last_transition_ticks: i64,
    now_ticks: i64,
    workload: i32,
    mode: i32,
    game_active: u8,
    real_idle: u8,
    user_input_idle: u8,
    smart_enabled: u8,
    prefer_idle: u8,
    package_power_present: u8,
    last_idle_exit_kind: u8,
    last_transition_kind: u8,
    now_kind: u8,
}

// Managed RustNativeCore.PowerModeInput mirrors this layout field by field.
const _: () = assert!(std::mem::size_of::<PowerModeInput>() == 104);

#[repr(C)]
#[derive(Clone, Copy)]
pub struct PowerModeState {
    performance_votes: i32,
    idle_votes: i32,
    exit_votes: i32,
    thermal_votes: i32,
    deferred_transitions: i32,
}

// Managed RustNativeCore.PowerModeState mirrors this layout field by field.
const _: () = assert!(std::mem::size_of::<PowerModeState>() == 20);

fn choose_mode(input: &PowerModeInput, state: &mut PowerModeState) -> i32 {
    const IDLE: i32 = 1;
    const BALANCED: i32 = 2;
    const PERFORMANCE: i32 = 3;
    let load = input.load.clamp(0.0, 100.0);
    let raw_load = input.raw_load.clamp(0.0, 100.0);
    let demand_load = if load.is_nan() || raw_load.is_nan() {
        f64::NAN
    } else {
        load.max(raw_load)
    };
    if input.game_active != 0 {
        state.thermal_votes = 0;
        state.performance_votes = 3;
        state.idle_votes = 0;
        state.exit_votes = 0;
        return PERFORMANCE;
    }
    let thermal_guard = input.smart_enabled != 0
        && spanky_ai_power_should_thermal_guard(
            input.game_active,
            input.predicted_temperature,
            demand_load,
            input.confidence,
        ) != 0;
    state.thermal_votes = if thermal_guard {
        state.thermal_votes.wrapping_add(1).min(3)
    } else {
        state.thermal_votes.wrapping_sub(1).max(0)
    };
    if state.thermal_votes >= 2 {
        state.performance_votes = 0;
        state.idle_votes = 0;
        state.exit_votes = 0;
        return BALANCED;
    }
    if thermal_guard {
        state.performance_votes = 0;
    }
    let package_power = if input.package_power_present != 0 {
        input.package_power
    } else {
        f64::NAN
    };
    let performance_signal = input.smart_enabled != 0
        && spanky_ai_power_has_performance_demand(
            input.game_active,
            demand_load,
            package_power,
            input.clock,
            input.anomaly,
            input.workload,
            input.confidence,
        ) != 0
        && !thermal_guard;
    let idle_signal = input.smart_enabled != 0
        && idle_allows_suggested(
            input.prefer_idle,
            input.workload,
            input.confidence,
            input.anomaly,
            demand_load,
            input.package_power_present,
            input.package_power,
        );
    let workload_flags = crate::ai_decision::spanky_ai_workload_flags(input.workload);
    let conservative = workload_flags < 0 || workload_flags & 1 != 0;
    if performance_signal {
        let gain = spanky_ai_power_performance_vote_gain(
            1,
            input.workload,
            input.confidence,
            demand_load,
            package_power,
        );
        state.performance_votes = state.performance_votes.wrapping_add(gain).min(3);
    } else if !conservative && !thermal_guard && (load >= 35.0 || raw_load >= 60.0) {
        let gain = spanky_ai_power_fallback_interactive_vote_gain(input.workload, demand_load);
        state.performance_votes = state.performance_votes.wrapping_add(gain).min(3);
    } else {
        state.performance_votes = 0;
    }
    if hysteresis_allow_idle_entry(
        input.real_idle,
        u8::from(idle_signal),
        input.user_input_idle,
        input.last_idle_exit_ticks,
        input.last_idle_exit_kind,
        input.now_ticks,
        input.now_kind,
    ) && raw_load < 35.0
        && !thermal_guard
        && !performance_signal
        && state.performance_votes == 0
    {
        state.idle_votes = state.idle_votes.wrapping_add(1);
    } else {
        state.idle_votes = 0;
    }
    if input.mode == PERFORMANCE {
        let power_cool = input.package_power_present == 0 || input.package_power < 70.0;
        let sustained_exit = !performance_signal
            && raw_load < 35.0
            && ((load < 30.0 && power_cool) || (load < 20.0 && raw_load < 20.0));
        state.exit_votes = if sustained_exit {
            state.exit_votes.wrapping_add(1)
        } else {
            0
        };
        if state.exit_votes < 4 {
            return PERFORMANCE;
        }
        if hysteresis_hold_performance(
            input.last_transition_ticks,
            input.last_transition_kind,
            input.now_ticks,
            input.now_kind,
            load,
            input.real_idle,
        ) {
            state.deferred_transitions = state.deferred_transitions.wrapping_add(1);
            return PERFORMANCE;
        }
        state.exit_votes = 0;
    } else {
        state.exit_votes = 0;
    }
    if state.performance_votes >= 2 {
        let urgent = demand_load >= 60.0
            || (performance_signal
                && spanky_ai_power_performance_vote_gain(
                    1,
                    input.workload,
                    input.confidence,
                    demand_load,
                    package_power,
                ) >= 3);
        if input.mode == BALANCED
            && hysteresis_hold_balanced(
                TransitionWindow {
                    last_ticks: input.last_transition_ticks,
                    last_kind: input.last_transition_kind,
                    now_ticks: input.now_ticks,
                    now_kind: input.now_kind,
                },
                load,
                raw_load,
                input.game_active,
                u8::from(urgent),
            )
        {
            state.deferred_transitions = state.deferred_transitions.wrapping_add(1);
            return BALANCED;
        }
        return PERFORMANCE;
    }
    if state.idle_votes >= 4 || (input.mode == IDLE && input.real_idle != 0) {
        return IDLE;
    }
    BALANCED
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_power_choose_mode(
    input: *const PowerModeInput,
    state: *mut PowerModeState,
) -> i32 {
    if input.is_null() || !input.is_aligned() || state.is_null() || !state.is_aligned() {
        return -1;
    }
    let input = &*input;
    const MAX_DATE: i64 = 3_155_378_975_999_999_999;
    if [
        input.last_idle_exit_ticks,
        input.last_transition_ticks,
        input.now_ticks,
    ]
    .iter()
    .any(|ticks| !(0..=MAX_DATE).contains(ticks))
        || [
            input.last_idle_exit_kind,
            input.last_transition_kind,
            input.now_kind,
        ]
        .iter()
        .any(|&kind| kind > 2)
        || [
            input.game_active,
            input.real_idle,
            input.user_input_idle,
            input.smart_enabled,
            input.prefer_idle,
            input.package_power_present,
        ]
        .iter()
        .any(|&value| value > 1)
    {
        return -1;
    }
    let mut next = *state;
    let mode = choose_mode(input, &mut next);
    *state = next;
    mode
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_mode_values(mode: i32) -> i32 {
    match mode {
        // Klid: EPP 26 (ne 30) a boost 4 (ne 3). Režim se přepíná až po ticku,
        // takže první sekundu po návratu uživatele stále platí klidová hodnota;
        // agresivnější režim zesíleného výkonu přitom v pravém klidu nic
        // ne stojí, protože boost se žádá jen při zátěži.
        1 => 26 | (4 << 8),
        3 => 12 | (4 << 8),
        _ => 20 | (4 << 8),
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_ownership_original(
    managed: u8,
    applied: i32,
    original: i32,
    current: i32,
    autonomous_epp: u8,
) -> i32 {
    if managed != 0 && (current == applied || autonomous_epp == 0) {
        original
    } else {
        current
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_observed_mode_commit(
    changed: u8,
    confirmed: u8,
    same_plan: u8,
) -> i32 {
    i32::from(changed == 0 || (confirmed != 0 && same_plan != 0))
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_mutation_due(
    epp_known: u8,
    current_epp: i32,
    desired_epp: i32,
    epp_enabled: u8,
    boost_known: u8,
    current_boost: i32,
    desired_boost: i32,
    boost_suppressed: u8,
) -> i32 {
    i32::from(
        (epp_known != 0 && epp_enabled != 0 && current_epp != desired_epp)
            || (boost_known != 0 && boost_suppressed == 0 && current_boost != desired_boost),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_refresh_due(
    previous: i64,
    now: i64,
    frequency: i64,
    interval_ticks: i64,
) -> i32 {
    i32::from(
        now > 0
            && frequency > 0
            && interval_ticks > 0
            && (previous == 0
                || (previous > 0
                    && now >= previous
                    && (now as f64 - previous as f64) / frequency as f64
                        > interval_ticks as f64 / 10_000_000.0)),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_wall_clock_due(
    now: i64,
    previous: i64,
    interval_ticks: i64,
    force: u8,
) -> i32 {
    i32::from(
        force != 0
            || previous == 0
            || now < previous
            || now as i128 - previous as i128 >= interval_ticks as i128,
    )
}

// Third-party idle policy. UTF-16 is borrowed, never copied/allocated. Lengths
// preserve embedded NULs and unpaired surrogates. ASCII policy literals use
// .NET OrdinalIgnoreCase's ASCII semantics (no Unicode lookalike folding).
unsafe fn third_party_text<'a>(ptr: *const u16, len: u32) -> Option<&'a [u16]> {
    if len > i32::MAX as u32 {
        return None;
    }
    if len == 0 {
        return Some(&[]);
    }
    if ptr.is_null() || !ptr.is_aligned() {
        return None;
    }
    Some(std::slice::from_raw_parts(ptr, len as usize))
}

fn third_party_ascii(value: &[u16], expected: &[u8], ignore_case: bool) -> bool {
    value.len() == expected.len()
        && value.iter().zip(expected).all(|(&a, &b)| {
            a <= 0x7f
                && if ignore_case {
                    (a as u8).eq_ignore_ascii_case(&b)
                } else {
                    a as u8 == b
                }
        })
}

fn third_party_blank(value: &[u16]) -> bool {
    value
        .iter()
        .all(|&c| char::from_u32(c as u32).is_some_and(crate::net_semantics::is_cs_whitespace))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_third_party_startup(
    app: *const u16,
    app_len: u32,
    name: *const u16,
    name_len: u32,
    executable: *const u16,
    executable_len: u32,
    source: *const u16,
    source_len: u32,
    run_path: *const u16,
    run_path_len: u32,
    enabled: u8,
    can_toggle: u8,
    current_user: u8,
    fully_qualified: u8,
) -> i32 {
    let (Some(app), Some(name), Some(executable), Some(source), Some(run_path)) = (
        third_party_text(app, app_len),
        third_party_text(name, name_len),
        third_party_text(executable, executable_len),
        third_party_text(source, source_len),
        third_party_text(run_path, run_path_len),
    ) else {
        return -1;
    };
    if enabled == 0
        || can_toggle == 0
        || current_user == 0
        || fully_qualified == 0
        || !third_party_ascii(source, b"Registry", true)
        || !third_party_ascii(
            run_path,
            br"Software\Microsoft\Windows\CurrentVersion\Run",
            true,
        )
        || third_party_blank(name)
        || third_party_blank(executable)
    {
        return 0;
    }
    // app is the canonical static key acquired by the existing C# index.
    const EXECUTABLES: &[(&[u8], &[u8])] = &[
        (b"discord", b"discord.exe"),
        (b"teams", b"ms-teams.exe"),
        (b"teams", b"Teams.exe"),
        (b"spotify", b"Spotify.exe"),
        (b"slack", b"slack.exe"),
        (b"zoom", b"Zoom.exe"),
        (b"zoom", b"ZoomWorkplace.exe"),
    ];
    let recognized = EXECUTABLES.iter().any(|(key, exe)| {
        third_party_ascii(app, key, false) && third_party_ascii(executable, exe, true)
    });
    if !recognized {
        return 0;
    }
    let unsafe_name = [
        b"updater".as_slice(),
        b"update service",
        b"anti-cheat",
        b"anticheat",
        b"security",
        b"defender",
        b"gearlink",
        b"armoury",
        b"firmware",
    ]
    .iter()
    .any(|label| {
        name.windows(label.len())
            .any(|part| third_party_ascii(part, label, true))
    });
    i32::from(!unsafe_name)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_third_party_touch(
    untrusted: u8,
    features_present: u8,
    app: *const u16,
    app_len: u32,
) -> i32 {
    let Some(app) = third_party_text(app, app_len) else {
        return -1;
    };
    // UserFeatureProfile.Keeps remains the managed profile boundary.
    i32::from(untrusted == 0 && features_present != 0 && !third_party_blank(app))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_third_party_keep_hold(
    kind: *const u16,
    kind_len: u32,
    enabled: u8,
    services_enabled: u8,
    tasks_enabled: u8,
    applied: i64,
    applied_kind: u8,
    now: i64,
) -> i32 {
    let Some(kind) = third_party_text(kind, kind_len) else {
        return -1;
    };
    // All three kind comparisons are case-sensitive. Only applied.Kind is
    // checked in the original; DateTime subtraction/equality ignore Kind.
    i32::from(
        enabled != 0
            && (!third_party_ascii(kind, b"service", false) || services_enabled != 0)
            && (!third_party_ascii(kind, b"task", false) || tasks_enabled != 0)
            && applied_kind == 1
            && applied > 0
            && applied <= now
            && (third_party_ascii(kind, b"startup", false)
                || now as i128 - (applied as i128) < 216_000_000_000),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_continuous(
    previous: i64,
    previous_kind: u8,
    now: i64,
) -> i32 {
    i32::from(
        previous_kind == 1 && previous <= now && now as i128 - previous as i128 <= 3_000_000_000,
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_recovery_due(
    owned_count: i32,
    previous: i64,
    previous_kind: u8,
    now: i64,
) -> i32 {
    i32::from(
        owned_count > 0
            && (previous == 0
                || previous_kind != 1
                || previous > now
                || now as i128 - previous as i128 >= 100_000_000),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_accumulate(enabled: u8, trusted: u8) -> i32 {
    i32::from(enabled != 0 && trusted != 0)
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_observe_reference(
    enabled: u8,
    services: u8,
    trusted: u8,
) -> i32 {
    i32::from(enabled != 0 && services != 0 && trusted != 0)
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_throttle_disabled(
    enabled: u8,
    owned_count: i32,
    reference_count: i32,
    previous: i64,
    previous_kind: u8,
    now: i64,
) -> i32 {
    i32::from(
        enabled == 0
            && owned_count == 0
            && reference_count == 0
            && previous_kind == 1
            && now >= previous
            && now as i128 - (previous as i128) < 300_000_000,
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_needs_startup(
    can_introduce: u8,
    owns_startup: u8,
    trusted: u8,
) -> i32 {
    i32::from(owns_startup != 0 || (can_introduce != 0 && trusted != 0))
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_skip_unowned(
    enabled: u8,
    can_introduce: u8,
    trusted: u8,
    owned_count: i32,
    reference_count: i32,
) -> i32 {
    i32::from(
        enabled != 0
            && owned_count == 0
            && reference_count == 0
            && (can_introduce == 0 || trusted == 0),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_restore_service(
    originally_running: u8,
    live_status: i32,
    live_mode: i32,
    recorded_mode_present: u8,
    recorded_mode: i32,
) -> i32 {
    i32::from(
        originally_running != 0
            && live_status == 1 // ServiceControllerStatus.Stopped
            && matches!(live_mode, 2 | 3)
            && (recorded_mode_present == 0 || recorded_mode == live_mode),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_restore_cooling_down(
    enabled: u8,
    owned_count: i32,
    previous: i64,
    previous_kind: u8,
    now: i64,
) -> i32 {
    i32::from(
        enabled == 0
            && owned_count > 0
            && previous_kind == 1
            && previous <= now
            && now as i128 - (previous as i128) < 300_000_000,
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_introduce(
    enabled: u8,
    quiet: u8,
    game: u8,
    managed_count: i32,
    measuring_service: u8,
    pending_reference: u8,
) -> i32 {
    i32::from(
        enabled != 0
            && quiet != 0
            && game == 0
            && managed_count < 3
            && measuring_service == 0
            && pending_reference == 0,
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_presence_restore(known: u8, running: u8) -> i32 {
    i32::from(known == 0 || running != 0)
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_retry_journal(
    previous: i64,
    previous_kind: u8,
    now: i64,
) -> i32 {
    i32::from(
        previous == 0
            || previous_kind != 1
            || now < previous
            || now as i128 - previous as i128 >= 600_000_000,
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_sample_stopped(present: u8, status: i32) -> i32 {
    i32::from(present != 0 && status == 1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_reduce(
    absent: i64,
    preference: i32,
    running: u8,
    game: u8,
    quiet: u8,
) -> i32 {
    // Unknown=0, Keep=1, Unused=2; other enum values follow Unknown as before.
    i32::from(
        running == 0
            && game == 0
            && quiet != 0
            && preference != 1
            && absent
                >= if preference == 2 {
                    12_000_000_000
                } else {
                    36_000_000_000
                },
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_accept_sample(
    applied: i64,
    last_sample: i64,
    telemetry: i64,
    telemetry_kind: u8,
    now: i64,
    now_kind: u8,
) -> i32 {
    // IsFresh(telemetry, now, 65 seconds); applied/lastSample Kind is not checked.
    i32::from(
        telemetry_kind == 1
            && now_kind == 1
            && telemetry != 0
            && now >= telemetry
            && now as i128 - telemetry as i128 <= 650_000_000
            && now as i128 - applied as i128 >= 1_200_000_000
            && (last_sample == 0 || telemetry as i128 - last_sample as i128 >= 500_000_000),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_comparable(
    samples: i32,
    min_cpu: f64,
    max_cpu: f64,
    min_ram: f64,
    max_ram: f64,
) -> i32 {
    // Null and present NaN both fail the original finite checks.
    i32::from(
        samples == 3
            && min_cpu.is_finite()
            && max_cpu.is_finite()
            && min_ram.is_finite()
            && max_ram.is_finite()
            && min_cpu >= 0.0
            && max_cpu <= 100.0
            && max_cpu >= min_cpu
            && min_ram > 0.0
            && max_ram >= min_ram
            && max_cpu - min_cpu <= 1.5
            && max_ram - min_ram <= 96.0,
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_positive_trend(
    baseline_cpu: f64,
    baseline_ram: f64,
    candidate_cpu: f64,
    candidate_ram: f64,
    samples: i32,
) -> i32 {
    if samples < 3
        || !baseline_cpu.is_finite()
        || !baseline_ram.is_finite()
        || !candidate_cpu.is_finite()
        || !candidate_ram.is_finite()
        || !(0.0..=100.0).contains(&baseline_cpu)
        || !(0.0..=100.0).contains(&candidate_cpu)
        || baseline_ram < 0.0
        || candidate_ram < 0.0
    {
        return 0;
    }
    let cpu_drop = baseline_cpu - candidate_cpu;
    let ram_increase = candidate_ram - baseline_ram;
    i32::from(
        (cpu_drop >= 0.8 && ram_increase >= -64.0) || (ram_increase >= 96.0 && cpu_drop >= -0.5),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_matched_aba(
    baseline_cpu: f64,
    baseline_ram: f64,
    candidate_cpu: f64,
    candidate_ram: f64,
    reference_cpu: f64,
    reference_ram: f64,
    reference_samples: i32,
    ref_min_cpu: f64,
    ref_max_cpu: f64,
    ref_min_ram: f64,
    ref_max_ram: f64,
) -> i32 {
    if spanky_ai_third_party_comparable(
        reference_samples,
        ref_min_cpu,
        ref_max_cpu,
        ref_min_ram,
        ref_max_ram,
    ) != 1
        || !baseline_cpu.is_finite()
        || !baseline_ram.is_finite()
        || !reference_cpu.is_finite()
        || !reference_ram.is_finite()
        || (reference_cpu - baseline_cpu).abs() > 0.6
        || (reference_ram - baseline_ram).abs() > 128.0
    {
        return 0;
    }
    spanky_ai_third_party_positive_trend(
        reference_cpu,
        reference_ram,
        candidate_cpu,
        candidate_ram,
        3,
    )
}

#[cfg(test)]
mod tests;
