//! Anti-oscillation dwell holds for idle re-entry and mode exit.

use super::{
    BALANCED_RECOVERY_DWELL_TICKS, IDLE_REENTRY_DWELL_TICKS, MINIMUM_PERFORMANCE_DWELL_TICKS,
};

// Both endpoints must be Utc, the start must be non-default (ticks != 0) and
// the elapsed ticks must be non-negative and strictly below the dwell limit.
pub(super) fn during(
    last_ticks: i64,
    last_kind: u8,
    now_ticks: i64,
    now_kind: u8,
    limit_ticks: i64,
) -> bool {
    last_kind == 1
        && now_kind == 1
        && last_ticks != 0
        && now_ticks >= last_ticks
        && now_ticks - last_ticks < limit_ticks
}

pub(super) fn hysteresis_allow_idle_entry(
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

pub(super) fn hysteresis_hold_performance(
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

pub(super) struct TransitionWindow {
    pub(super) last_ticks: i64,
    pub(super) last_kind: u8,
    pub(super) now_ticks: i64,
    pub(super) now_kind: u8,
}

pub(super) fn hysteresis_hold_balanced(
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
