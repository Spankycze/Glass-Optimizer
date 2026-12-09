use std::io;

use crate::time::TICKS_PER_SECOND;

use crate::adaptive_power_types::PerformanceSample;

use super::super::samples::Sample;
use super::super::{text_length, utf16};
use super::Functions;

impl Functions {
    pub(crate) fn comparable_preflight(
        &self,
        first: &PerformanceSample,
        second: &PerformanceSample,
    ) -> io::Result<bool> {
        // SAFETY: Obě vzorková struktura a jejich UTF-16 buffer žijí po celé volání.
        let result = unsafe { (self.epp_preflight)(first, 1, second, 1, 1) };
        match result {
            0 => Ok(false),
            1 => Ok(true),
            _ => Err(io::Error::other("Neplatný preflight verdikt")),
        }
    }

    pub(crate) fn preflight_gap_valid(&self, first: i64, now: i64, frequency: i64) -> bool {
        // SAFETY: Čistá monotonic politika nepřebírá ukazatele.
        unsafe { (self.epp_opportunity_timing)(0, first, now, frequency, 1, 1, 0, 0) == 1 }
    }

    pub(crate) fn preflight_due(&self, deadline: i64, now: i64) -> bool {
        // SAFETY: Čistá monotonic politika nepřebírá ukazatele.
        unsafe { (self.epp_opportunity_timing)(1, deadline, now, 0, 1, 1, 0, 0) == 1 }
    }

    pub(crate) fn preflight_deadline(&self, current: i64, frequency: i64, seconds: i64) -> i64 {
        // SAFETY: Čistá monotonic politika nepřebírá ukazatele.
        unsafe {
            (self.epp_preflight_deadline)(
                current,
                frequency,
                seconds.saturating_mul(TICKS_PER_SECOND),
            )
        }
    }

    pub(crate) fn preflight_retry_delay(&self, sample: &Sample) -> io::Result<i64> {
        let text = utf16(&sample.reason);
        // SAFETY: text žije po celé volání a délka nezahrnuje terminátor.
        let result = unsafe {
            (self.epp_preflight_delay)(
                u8::from(sample.valid),
                sample.cpu,
                text.as_ptr(),
                text_length(&text),
            )
        };
        match result {
            5 => Ok(5),
            60 => Ok(60),
            _ => Err(io::Error::other("Neplatný preflight retry delay")),
        }
    }

    pub(crate) fn opportunity(&self, flags: u32, cpu: f64, temperature: Option<f64>) -> i32 {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        unsafe { (self.epp_opportunity)(0, flags, cpu, temperature.unwrap_or(0.0)) }
    }

    pub(crate) fn opportunity_gate(&self, flags: u32, cpu: f64, temperature: Option<f64>) -> i32 {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        unsafe { (self.epp_opportunity)(1, flags, cpu, temperature.unwrap_or(0.0)) }
    }

    pub(crate) fn evidence(&self, query: u32, value: &str) -> i32 {
        let text = utf16(value);
        // SAFETY: text žije po celé volání a délka nezahrnuje terminátor.
        unsafe { (self.epp_evidence)(query, text.as_ptr(), text_length(&text)) }
    }

    pub(crate) fn trial_timeout(&self, started: i64, now: i64, frequency: i64) -> bool {
        // SAFETY: Čistá monotonic politika nepřebírá ukazatele.
        unsafe { (self.epp_timing)(0, started, now, frequency) == 1 }
    }

    pub(crate) fn sample_due(&self, previous: i64, now: i64, frequency: i64) -> i32 {
        // SAFETY: Čistá monotonic politika nepřebírá ukazatele.
        unsafe { (self.epp_timing)(1, previous, now, frequency) }
    }

    pub(crate) fn activate(&self, statistical: bool, thermal: bool, persisted: bool) -> bool {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        unsafe {
            (self.epp_activate)(
                u8::from(statistical),
                u8::from(thermal),
                u8::from(persisted),
            ) == 1
        }
    }

    pub(crate) fn thermal_guard(&self, baseline: f64, candidate: f64, reference: f64) -> bool {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        unsafe { (self.epp_thermal)(baseline, candidate, reference) == 1 }
    }

    pub(crate) fn cooldown_active(
        &self,
        checked: i64,
        now: i64,
        evidence: &str,
    ) -> io::Result<bool> {
        let text = utf16(evidence);
        // SAFETY: text žije po celé volání a délka nezahrnuje terminátor.
        let result = unsafe { (self.epp_time)(1, checked, now, text.as_ptr(), text_length(&text)) };
        match result {
            0 => Ok(false),
            1 => Ok(true),
            _ => Err(io::Error::other("Neplatný EPP cooldown verdikt")),
        }
    }

    pub(crate) fn early_abort(
        &self,
        phase: &str,
        baseline: usize,
        candidate: usize,
        reference: usize,
        reason: &str,
    ) -> bool {
        let phase = utf16(phase);
        let reason = utf16(reason);
        // SAFETY: Oba UTF-16 buffer žijí po celé volání; délky jsou jejich skutečné délky.
        unsafe {
            (self.epp_early_abort)(
                phase.as_ptr(),
                text_length(&phase),
                baseline as i32,
                candidate as i32,
                reference as i32,
                reason.as_ptr(),
                text_length(&reason),
            ) == 1
        }
    }
}
