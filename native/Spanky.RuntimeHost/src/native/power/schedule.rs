use std::io;

use crate::adaptive_power_types::*;

use super::super::policy::verdict;
use super::super::*;

impl NativeCore {
    pub(crate) fn power_status_write_due(
        &self,
        changed: bool,
        last: i64,
        now: i64,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe { (self.power.status_write_due)(u8::from(changed), last, now) })
    }

    pub(crate) fn power_status_reuse(
        &self,
        known: bool,
        mutated: bool,
        status: Option<&str>,
        preflight: Option<&str>,
    ) -> io::Result<bool> {
        let status = status
            .map(str::encode_utf16)
            .map(|text| text.chain(Some(0)).collect::<Vec<_>>());
        let preflight = preflight
            .map(str::encode_utf16)
            .map(|text| text.chain(Some(0)).collect::<Vec<_>>());
        // SAFETY: Oba buffery žijí po celé volání a délky nepočítají terminátor.
        verdict(unsafe {
            (self.power.status_reuse)(
                u8::from(known),
                u8::from(mutated),
                status.as_ref().map_or(std::ptr::null(), Vec::as_ptr),
                status
                    .as_ref()
                    .map_or(0, |value| value.len().saturating_sub(1) as u32),
                preflight.as_ref().map_or(std::ptr::null(), Vec::as_ptr),
                preflight
                    .as_ref()
                    .map_or(0, |value| value.len().saturating_sub(1) as u32),
            )
        })
    }

    pub(crate) fn choose_power_mode(
        &self,
        input: &PowerModeInput,
        state: &mut PowerModeState,
    ) -> io::Result<i32> {
        let mut next = *state;
        // SAFETY: Obě repr(C) struktury mají ověřenou velikost a žijí po celé volání.
        let mode = unsafe { (self.power.choose_mode)(input, &mut next) };
        if !(1..=3).contains(&mode) {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "NativeCore vrátil neplatný power režim",
            ));
        }
        *state = next;
        Ok(mode)
    }

    pub(crate) fn power_mode_values(&self, mode: i32) -> io::Result<(i32, i32)> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        let values = unsafe { (self.power.mode_values)(mode) };
        if values < 0 {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "Neplatné EPP/Boost hodnoty",
            ));
        }
        Ok((values & 255, values >> 8))
    }

    pub(crate) fn power_ownership_original(
        &self,
        managed: bool,
        applied: i32,
        original: i32,
        current: i32,
        autonomous_epp: bool,
    ) -> io::Result<i32> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        Ok(unsafe {
            (self.power.ownership_original)(
                u8::from(managed),
                applied,
                original,
                current,
                u8::from(autonomous_epp),
            )
        })
    }

    pub(crate) fn power_observed_mode_commit(
        &self,
        changed: bool,
        confirmed: bool,
        same_plan: bool,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe {
            (self.power.observed_mode_commit)(
                u8::from(changed),
                u8::from(confirmed),
                u8::from(same_plan),
            )
        })
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Argumenty odpovídají ABI politiky mutace."
    )]
    pub(crate) fn power_mutation_due(
        &self,
        epp_known: bool,
        current_epp: i32,
        desired_epp: i32,
        epp_enabled: bool,
        boost_known: bool,
        current_boost: i32,
        desired_boost: i32,
        boost_suppressed: bool,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe {
            (self.power.mutation_due)(
                u8::from(epp_known),
                current_epp,
                desired_epp,
                u8::from(epp_enabled),
                u8::from(boost_known),
                current_boost,
                desired_boost,
                u8::from(boost_suppressed),
            )
        })
    }

    pub(crate) fn power_refresh_due(
        &self,
        previous: i64,
        now: i64,
        frequency: i64,
        interval_ticks: i64,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe { (self.power.refresh_due)(previous, now, frequency, interval_ticks) })
    }

    pub(crate) fn power_wall_clock_due(
        &self,
        now: i64,
        previous: i64,
        interval_ticks: i64,
        force: bool,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe {
            (self.power.wall_clock_due)(now, previous, interval_ticks, u8::from(force))
        })
    }
}
