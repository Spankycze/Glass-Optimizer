//! Adaptive scan, CPU window and process CPU evidence exports.

use std::io;

use crate::native::{verdict, NativeCore};

impl NativeCore {
    pub(crate) fn adaptive_idle_is_real(
        &self,
        cpu_percent: f64,
        user_input_idle: bool,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe { (self.power.adaptive_idle)(cpu_percent, u8::from(user_input_idle)) })
    }

    pub(crate) fn adaptive_scan_interval(
        &self,
        workload: i32,
        game_active: bool,
        cpu_percent: Option<f64>,
        user_away: bool,
    ) -> io::Result<i32> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        let value = unsafe {
            (self.power.scan_interval)(
                workload,
                u8::from(game_active),
                u8::from(cpu_percent.is_some()),
                cpu_percent.unwrap_or(0.0),
                u8::from(user_away),
            )
        };
        if matches!(value, 2 | 3 | 4 | 5 | 15) {
            Ok(value)
        } else {
            Err(io::Error::other("Neplatný adaptive scan interval"))
        }
    }

    pub(crate) fn adaptive_cpu_window_seconds(
        &self,
        previous: i64,
        current: i64,
        frequency: i64,
    ) -> io::Result<f64> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        let value = unsafe { (self.power.cpu_window_seconds)(previous, current, frequency) };
        if value.is_finite() {
            Ok(value)
        } else {
            Err(io::Error::other("Neplatné CPU okno"))
        }
    }

    pub(crate) fn adaptive_cpu_window_comparable(
        &self,
        previous: i64,
        current: i64,
        frequency: i64,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe { (self.power.cpu_window_comparable)(previous, current, frequency) })
    }

    pub(crate) fn adaptive_same_foreground(
        &self,
        before_window: i64,
        before_pid: i32,
        after_window: i64,
        after_pid: i32,
    ) -> io::Result<bool> {
        // SAFETY: Handle jsou hodnoty, nikoli dereferované ukazatele.
        verdict(unsafe {
            (self.power.same_foreground)(
                before_window as isize,
                before_pid,
                after_window as isize,
                after_pid,
            )
        })
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Argumenty odpovídají ABI reuse politiky."
    )]
    pub(crate) fn adaptive_can_reuse(
        &self,
        last_ticks: i64,
        now_ticks: i64,
        interval_ticks: i64,
        previous_pid: i32,
        current_pid: i32,
        has_window: bool,
        previous_window: i64,
        current_window: i64,
    ) -> io::Result<bool> {
        // SAFETY: Handle jsou hodnoty, nikoli dereferované ukazatele.
        verdict(unsafe {
            (self.power.can_reuse)(
                last_ticks,
                now_ticks,
                interval_ticks,
                previous_pid,
                current_pid,
                u8::from(has_window),
                previous_window as isize,
                current_window as isize,
            )
        })
    }

    pub(crate) fn process_counter_comparable(
        &self,
        readable: bool,
        previous_seen: bool,
        previous_ticks: i64,
        current_ticks: i64,
        window_seconds: f64,
        logical: i32,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe {
            (self.power.comparable_counter)(
                u8::from(readable),
                u8::from(previous_seen),
                previous_ticks,
                current_ticks,
                window_seconds,
                logical,
            )
        })
    }

    pub(crate) fn process_foreground_coverage(
        &self,
        comparable: i32,
        process_count: i32,
        foreground_comparable: bool,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe {
            (self.power.foreground_coverage)(
                comparable,
                process_count,
                u8::from(foreground_comparable),
            )
        })
    }

    pub(crate) fn process_cpu_percent(
        &self,
        instances: i32,
        comparable: bool,
        consumed_seconds: f64,
        window_seconds: f64,
        logical: i32,
    ) -> io::Result<Option<f64>> {
        let mut value = 0.0;
        // SAFETY: Výstupní f64 žije po celé volání.
        let result = unsafe {
            (self.power.try_percent)(
                instances,
                u8::from(comparable),
                consumed_seconds,
                window_seconds,
                logical,
                &mut value,
            )
        };
        match result {
            0 => Ok(None),
            1 => Ok(Some(value)),
            _ => Err(io::Error::other("Neplatný process CPU percent")),
        }
    }
}
