use super::hysteresis::{
    hysteresis_allow_idle_entry, hysteresis_hold_balanced, hysteresis_hold_performance,
    TransitionWindow,
};
use super::signals::{
    idle_allows_suggested, spanky_ai_power_fallback_interactive_vote_gain,
    spanky_ai_power_has_performance_demand, spanky_ai_power_performance_vote_gain,
    spanky_ai_power_should_thermal_guard,
};

#[repr(C)]
pub struct PowerModeInput {
    pub(super) load: f64,
    pub(super) raw_load: f64,
    pub(super) package_power: f64,
    pub(super) clock: f64,
    pub(super) predicted_temperature: f64,
    pub(super) confidence: f64,
    pub(super) anomaly: f64,
    pub(super) last_idle_exit_ticks: i64,
    pub(super) last_transition_ticks: i64,
    pub(super) now_ticks: i64,
    pub(super) workload: i32,
    pub(super) mode: i32,
    pub(super) game_active: u8,
    pub(super) real_idle: u8,
    pub(super) user_input_idle: u8,
    pub(super) smart_enabled: u8,
    pub(super) prefer_idle: u8,
    pub(super) package_power_present: u8,
    pub(super) last_idle_exit_kind: u8,
    pub(super) last_transition_kind: u8,
    pub(super) now_kind: u8,
}

// Managed RustNativeCore.PowerModeInput mirrors this layout field by field.

const _: () = assert!(std::mem::size_of::<PowerModeInput>() == 104);

#[repr(C)]
#[derive(Clone, Copy)]
pub struct PowerModeState {
    pub(super) performance_votes: i32,
    pub(super) idle_votes: i32,
    pub(super) exit_votes: i32,
    pub(super) thermal_votes: i32,
    pub(super) deferred_transitions: i32,
}

// Managed RustNativeCore.PowerModeState mirrors this layout field by field.

const _: () = assert!(std::mem::size_of::<PowerModeState>() == 20);

pub(super) fn choose_mode(input: &PowerModeInput, state: &mut PowerModeState) -> i32 {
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
