use super::*;

impl Functions {

    pub(crate) fn load(core: &NativeCore) -> io::Result<Self> {
        if core.version() < MIN_ABI {
            return Err(io::Error::new(
                io::ErrorKind::Unsupported,
                "NativeCore nepodporuje minimální EPP ABI",
            ));
        }
        macro_rules! export {
            ($kind:ty, $name:literal) => {
                core.export::<$kind>($name)?
            };
        }
        Ok(Self {
            sample_cpu: export!(SampleCpu, "ai_sample_cpu"),
            process_cpu: export!(ProcessCpu, "ai_process_cpu"),
            sample_coverage: export!(SampleCoverage, "ai_sample_coverage"),
            sample_cpu_comparable: export!(SampleCpuComparable, "ai_sample_cpu_comparable"),
            used_memory: export!(UsedMemory, "ai_sample_used_memory_mb"),
            sample_temperature: export!(SampleTemperature, "ai_sample_temperature"),
            reason_text: export!(ReasonText, "ai_reason_text"),
            fixed_work: export!(FixedWork, "ai_fixed_work"),
            read_physical_memory: export!(ReadPhysicalMemory, "try_read_physical_memory"),
            read_system_times: export!(ReadSystemTimes, "try_read_system_times"),
            read_foreground: export!(ReadForeground, "try_read_foreground_window_identity"),
            read_system_identity: export!(ReadSystemIdentity, "get_system_identity_utf8"),
            history_create: export!(HistoryCreate, "process_cpu_history_create"),
            history_destroy: export!(HistoryDestroy, "process_cpu_history_destroy"),
            history_snapshot: export!(HistorySnapshot, "get_process_cpu_history_snapshot_utf8"),
            history_commit: export!(HistoryCommit, "process_cpu_history_commit"),
            accumulator_create: export!(OpaqueCreate, "ai_accumulator_create"),
            accumulator_destroy: export!(OpaqueDestroy, "ai_accumulator_destroy"),
            accumulator_reset: export!(AccumulatorReset, "ai_accumulator_reset"),
            accumulator_add: export!(AccumulatorAdd, "ai_accumulator_add"),
            accumulator_total: export!(AccumulatorTotal, "ai_accumulator_total"),
            candidate_query: export!(CandidateQuery, "ai_candidate_query"),
            denied_create: export!(OpaqueCreate, "ai_cpu_denied_create"),
            denied_destroy: export!(OpaqueDestroy, "ai_cpu_denied_destroy"),
            denied_begin: export!(DeniedBegin, "ai_cpu_denied_begin_cycle"),
            denied_probe: export!(DeniedProbe, "ai_cpu_denied_probe_skip"),
            denied_confirm: export!(DeniedConfirm, "ai_cpu_denied_confirm_skip"),
            performance_sample_blocker: export!(
                PerformanceSampleBlocker,
                "ai_performance_sample_blocker"
            ),
            performance_window_blocker: export!(
                PerformanceWindowBlocker,
                "ai_performance_window_blocker"
            ),
            performance_window_median: export!(
                PerformanceWindowMedian,
                "ai_performance_window_median"
            ),
            performance_compare: export!(PerformanceCompare, "ai_performance_compare"),
            epp_preflight: export!(EppPreflight, "ai_epp_preflight"),
            epp_opportunity_timing: export!(EppOpportunityTiming, "ai_epp_opportunity_timing"),
            epp_preflight_deadline: export!(EppPreflightDeadline, "ai_epp_preflight_deadline"),
            epp_preflight_delay: export!(EppPreflightDelay, "ai_epp_preflight_delay"),
            epp_opportunity: export!(EppOpportunity, "ai_epp_opportunity"),
            epp_evidence: export!(EppEvidence, "ai_epp_evidence"),
            epp_timing: export!(EppTiming, "ai_epp_timing"),
            epp_activate: export!(EppActivate, "ai_epp_activate"),
            epp_thermal: export!(EppThermal, "ai_epp_thermal"),
            epp_time: export!(EppTime, "ai_epp_time"),
            epp_early_abort: export!(EppEarlyAbort, "ai_epp_early_abort"),
            epp_approval: export!(EppApprovalCheck, "ai_epp_approval"),
            epp_identity: export!(EppIdentity, "ai_epp_identity"),
            epp_foreground_comparable: export!(
                EppForegroundComparable,
                "ai_epp_foreground_is_comparable"
            ),
            epp_window_can_retry: export!(EppWindowCanRetry, "ai_epp_window_can_retry"),
        })
    }

    pub(crate) fn read_system_times(&self) -> io::Result<(u64, u64, u64)> {
        let mut idle = 0_u64;
        let mut kernel = 0_u64;
        let mut user = 0_u64;
        // SAFETY: Všechny tři výstupní ukazatele směřují na platné lokální u64.
        let result = unsafe { (self.read_system_times)(&mut idle, &mut kernel, &mut user) };
        if result == 1 {
            Ok((idle, kernel, user))
        } else {
            Err(io::Error::other("NativeCore nečetl systémové CPU čítače"))
        }
    }

    pub(crate) fn read_physical_memory(&self) -> io::Result<(u64, u64)> {
        let mut total = 0_u64;
        let mut available = 0_u64;
        // SAFETY: Oba výstupní ukazatele směřují na platné lokální u64.
        let result = unsafe { (self.read_physical_memory)(&mut total, &mut available) };
        if result == 1 {
            Ok((total, available))
        } else {
            Err(io::Error::other("NativeCore nečetl fyzickou paměť"))
        }
    }

    pub(crate) fn read_foreground(&self) -> io::Result<Option<(i64, i32)>> {
        let mut window = 0_isize;
        let mut process_id = 0_u32;
        // SAFETY: Oba výstupní ukazatele směřují na platné lokální hodnoty.
        let result = unsafe { (self.read_foreground)(&mut window, &mut process_id) };
        match result {
            0 => Ok(None),
            1 => {
                let pid = i32::try_from(process_id)
                    .map_err(|_| io::Error::other("Přetékající foreground PID"))?;
                Ok(Some((window as i64, pid)))
            }
            _ => Err(io::Error::other("Neplatné foreground identity")),
        }
    }

    pub(crate) fn cpu_percent(
        &self,
        warmed: bool,
        idle: u64,
        previous_idle: u64,
        total: u64,
        previous_total: u64,
    ) -> f64 {
        // SAFETY: Čistá numerická politika nepřebírá ukazatele.
        unsafe { (self.sample_cpu)(u8::from(warmed), idle, previous_idle, total, previous_total) }
    }

    pub(crate) fn process_cpu(&self, delta_ticks: i64, elapsed_ticks: i64, processors: i32) -> f64 {
        // SAFETY: Čistá numerická politika nepřebírá ukazatele.
        unsafe { (self.process_cpu)(delta_ticks, elapsed_ticks, processors) }
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Argumenty odpovídají NativeCore sample ABI."
    )]

    pub(crate) fn cpu_comparable(
        &self,
        previous_readable: bool,
        previous_ticks: i64,
        now_ticks: i64,
        previous_total: u64,
        total: u64,
        previous_idle: u64,
        idle: u64,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika přijímá pouze hodnoty a žádné ukazatele.
        let result = unsafe {
            (self.sample_cpu_comparable)(
                u8::from(previous_readable),
                previous_ticks,
                now_ticks,
                previous_total,
                total,
                previous_idle,
                idle,
            )
        };
        match result {
            0 => Ok(false),
            1 => Ok(true),
            _ => Err(io::Error::other("Neplatné CPU comparability verdikt")),
        }
    }

    pub(crate) fn used_memory_mb(&self, total: u64, available: u64) -> io::Result<Option<f64>> {
        let mut value = f64::NAN;
        // SAFETY: Výstupní ukazatel směřuje na platnou lokální f64.
        let result = unsafe { (self.used_memory)(total, available, &mut value) };
        match result {
            0 => Ok(None),
            1 => Ok(Some(value)),
            _ => Err(io::Error::other("Neplatné used-memory verdikt")),
        }
    }

    pub(crate) fn fresh_temperature(
        &self,
        now_ticks: i64,
        updated_ticks: i64,
        temperature: Option<f64>,
    ) -> io::Result<Option<f64>> {
        let mut value = f64::NAN;
        // SAFETY: Výstupní ukazatel směřuje na platnou lokální f64.
        let result = unsafe {
            (self.sample_temperature)(
                now_ticks,
                updated_ticks,
                u8::from(temperature.is_some()),
                temperature.unwrap_or(f64::NAN),
                &mut value,
            )
        };
        match result {
            0 => Ok(None),
            1 => Ok(Some(value)),
            _ => Err(io::Error::other("Neplatné temperature freshness verdikt")),
        }
    }

    pub(crate) fn reason_text(&self, table: u32, code: i32) -> io::Result<String> {
        let mut length = 0_u32;
        // SAFETY: length ukazuje na platný výstup; null output s nulovou kapacitou je size query.
        let result =
            unsafe { (self.reason_text)(table, code, std::ptr::null_mut(), 0, &mut length) };
        if result != 1 || length as usize > MAX_REASON_TEXT {
            return Err(io::Error::other("NativeCore nevrátil platný reason text"));
        }
        if length == 0 {
            return Ok(String::new());
        }
        let mut output = vec![0_u16; length as usize];
        let mut written = 0_u32;
        // SAFETY: output obsahuje length writable u16 slotů a written je platný výstup.
        let result =
            unsafe { (self.reason_text)(table, code, output.as_mut_ptr(), length, &mut written) };
        if result != 1 || written != length {
            return Err(io::Error::other("NativeCore nezkopíroval reason text"));
        }
        String::from_utf16(&output).map_err(|_| io::Error::other("Reason text není validní UTF-16"))
    }

    pub(crate) fn performance_reason(&self, code: i32) -> String {
        self.reason_text(1, code)
            .ok()
            .filter(|text| !text.is_empty())
            .unwrap_or_else(|| EVIDENCE_UNAVAILABLE.to_owned())
    }

    pub(crate) fn coverage_reason(&self, code: i32) -> String {
        self.reason_text(2, code)
            .ok()
            .filter(|text| !text.is_empty())
            .unwrap_or_else(|| ACCUMULATOR_UNAVAILABLE.to_owned())
    }

    pub(crate) fn run_fixed_work(&self) -> io::Result<()> {
        let mut output = 0_u32;
        // SAFETY: Výstupní ukazatel směřuje na platnou lokální u32.
        let result = unsafe { (self.fixed_work)(&mut output) };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::other(
                "NativeCore fixed-work měření není dostupné",
            ))
        }
    }

    pub(crate) fn sample_blocker(&self, sample: &PerformanceSample) -> io::Result<i32> {
        // SAFETY: sample je platná repr(C) struktura po celou dobu volání.
        let result = unsafe { (self.performance_sample_blocker)(sample) };
        if (0..=6).contains(&result) {
            Ok(result)
        } else {
            Err(io::Error::other("Neplatný sample blocker"))
        }
    }

    pub(crate) fn window_blocker(&self, samples: &[PerformanceSample]) -> io::Result<i32> {
        // SAFETY: samples je platné pole PerformanceSample o délce count.
        let result =
            unsafe { (self.performance_window_blocker)(samples.as_ptr(), samples.len() as u32) };
        if result == 0 || (10..=14).contains(&result) {
            Ok(result)
        } else {
            Err(io::Error::other("Neplatný window blocker"))
        }
    }
}
