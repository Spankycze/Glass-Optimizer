use std::io;

use crate::adaptive_power_types::{EppApproval, SavedEppState};

use super::super::{text_length, utf16};
use super::Functions;

impl Functions {
    pub(crate) fn approval_prerequisites(
        &self,
        state: &SavedEppState,
        plan: &str,
        build: i32,
        now: i64,
    ) -> io::Result<bool> {
        let saved_plan = utf16(&state.plan);
        let current_plan = utf16(plan);
        let cpu = utf16(&state.cpu_identity);
        let value = EppApproval {
            plan: saved_plan.as_ptr(),
            current_plan: current_plan.as_ptr(),
            cpu: cpu.as_ptr(),
            plan_len: text_length(&saved_plan),
            current_plan_len: text_length(&current_plan),
            cpu_len: text_length(&cpu),
            epp: state.epp,
            build: state.windows_build,
            current_build: build,
            checked: state.checked_utc.ticks(),
            now,
        };
        // SAFETY: value i všechny tři UTF-16 buffer žijí po celé dobu volání.
        let result = unsafe { (self.epp_approval)(&value) };
        match result {
            0 => Ok(false),
            1 => Ok(true),
            _ => Err(io::Error::other("Neplatný EPP approval verdikt")),
        }
    }

    pub(crate) fn identity_verified(
        &self,
        state: &SavedEppState,
        current: &str,
    ) -> io::Result<bool> {
        let cpu = utf16(&state.cpu_identity);
        let current = utf16(current);
        let evidence = utf16(&state.evidence);
        // SAFETY: Všechny tři UTF-16 buffer žijí po celou dobu volání.
        let result = unsafe {
            (self.epp_identity)(
                cpu.as_ptr(),
                text_length(&cpu),
                current.as_ptr(),
                text_length(&current),
                evidence.as_ptr(),
                text_length(&evidence),
            )
        };
        match result {
            0 => Ok(false),
            1 => Ok(true),
            _ => Err(io::Error::other("Neplatný EPP identity verdikt")),
        }
    }

    pub(crate) fn foreground_comparable(
        &self,
        before: (i64, i32),
        after: (i64, i32),
        found: bool,
        name: &str,
        cpu: f64,
    ) -> io::Result<bool> {
        let name = utf16(name);
        // SAFETY: name žije po celé volání; HWND jsou hodnotové handly.
        let result = unsafe {
            (self.epp_foreground_comparable)(
                before.0,
                before.1,
                after.0,
                after.1,
                u8::from(found),
                name.as_ptr(),
                cpu,
            )
        };
        match result {
            0 => Ok(false),
            1 => Ok(true),
            _ => Err(io::Error::other(
                "Neplatný foreground comparability verdikt",
            )),
        }
    }

    pub(crate) fn window_can_retry(
        &self,
        blocker: &str,
        phase_retries: u8,
        trial_retries: u8,
    ) -> io::Result<bool> {
        let blocker: Vec<u16> = blocker.encode_utf16().chain(Some(0)).collect();
        // SAFETY: blocker je NUL-ukončený UTF-16 buffer a žije po celé volání.
        let result = unsafe {
            (self.epp_window_can_retry)(
                blocker.as_ptr(),
                i32::from(phase_retries),
                i32::from(trial_retries),
            )
        };
        match result {
            0 => Ok(false),
            1 => Ok(true),
            _ => Err(io::Error::other("Neplatný window retry verdikt")),
        }
    }
}
