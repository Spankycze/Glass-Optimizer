use super::*;

impl Functions {

    pub(crate) fn window_median(
        &self,
        samples: &[PerformanceSample],
        metric: u32,
    ) -> io::Result<f64> {
        let mut value = f64::NAN;
        // SAFETY: samples i výstupní median žijí po celou dobu volání.
        let result = unsafe {
            (self.performance_window_median)(
                samples.as_ptr(),
                samples.len() as u32,
                metric,
                &mut value,
            )
        };
        if result == 1 && value.is_finite() {
            Ok(value)
        } else {
            Err(io::Error::other("Neplatný window median"))
        }
    }

    pub(crate) fn compare(
        &self,
        baseline: &[PerformanceSample],
        candidate: &[PerformanceSample],
        reference: &[PerformanceSample],
    ) -> io::Result<(i32, f64)> {
        let mut improvement = 0.0_f64;
        // SAFETY: Všechna pole a výstupní improvement žijí po celou dobu volání.
        let result = unsafe {
            (self.performance_compare)(
                baseline.as_ptr(),
                baseline.len() as u32,
                candidate.as_ptr(),
                candidate.len() as u32,
                reference.as_ptr(),
                reference.len() as u32,
                &mut improvement,
            )
        };
        let valid = result == 0 || (10..=16).contains(&result) || (21..=30).contains(&result);
        if !valid || (result == 0 && !improvement.is_finite()) {
            return Err(io::Error::other("Neplatný A/B/A compare verdikt"));
        }
        Ok((result, if result == 0 { improvement } else { 0.0 }))
    }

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
