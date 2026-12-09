use std::ffi::c_void;
use std::io::{self};
use std::time::{Duration, Instant};

use crate::adaptive_power_types::{parse_process_snapshot, PerformanceSample, RawProcessRow};
use crate::cancel::{CancellationToken, WaitOutcome};
use crate::time::DotNetDateTime;

use super::*;

pub(crate) struct ProcessHistory {
    pub(crate) handle: isize,
    pub(crate) functions: Functions,
}

impl ProcessHistory {
    pub(crate) fn new(functions: Functions) -> io::Result<Self> {
        // SAFETY: Export vytváří vlastněný native handle bez argumentů.
        let handle = unsafe { (functions.history_create)() };
        if handle <= 0 {
            return Err(io::Error::other(
                "NativeCore nevytvořil process CPU historii",
            ));
        }
        Ok(Self { handle, functions })
    }

    pub(crate) fn snapshot(&mut self) -> io::Result<(Vec<RawProcessRow>, u64)> {
        let mut preparation_id = 0_u64;
        let handle = self.handle;
        let snapshot = self.functions.history_snapshot;
        let text = read_utf8_snapshot(|buffer, capacity| {
            // SAFETY: handle vlastní tato instance; buffer a preparation ID žijí po celé volání.
            unsafe { snapshot(handle, buffer, capacity, &mut preparation_id) }
        })?;
        if preparation_id == 0 {
            return Err(io::Error::other("Process CPU snapshot nemá preparation ID"));
        }
        Ok((parse_process_snapshot(&text)?, preparation_id))
    }

    pub(crate) fn commit(
        &mut self,
        preparation_id: u64,
        retained: &[u8],
        row_count: usize,
    ) -> io::Result<()> {
        if preparation_id == 0
            || retained.len() != row_count.div_ceil(8)
            || row_count > u32::MAX as usize
        {
            return Err(invalid_data("Neplatný process CPU commit"));
        }
        // SAFETY: handle vlastní tato instance; retained je platný buffer přesné délky.
        let result = unsafe {
            (self.functions.history_commit)(
                self.handle,
                preparation_id,
                retained.as_ptr(),
                retained.len() as u32,
                row_count as u32,
            )
        };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::other("NativeCore odmítl process CPU commit"))
        }
    }
}

impl Drop for ProcessHistory {
    fn drop(&mut self) {
        // SAFETY: Handle vlastní tato instance a je uvolněn právě jednou.
        unsafe { (self.functions.history_destroy)(self.handle) };
    }
}

pub(crate) struct Accumulator {
    pub(crate) handle: isize,
    pub(crate) functions: Functions,
}

impl Accumulator {
    pub(crate) fn new(functions: Functions) -> io::Result<Self> {
        // SAFETY: Export vytváří vlastněný native handle bez argumentů.
        let handle = unsafe { (functions.accumulator_create)() };
        if handle.is_null() {
            return Err(io::Error::other(
                "NativeCore nevytvořil process accumulator",
            ));
        }
        Ok(Self {
            handle: handle as isize,
            functions,
        })
    }

    pub(crate) fn pointer(&self) -> *mut c_void {
        self.handle as *mut c_void
    }

    pub(crate) fn reset(&mut self) -> io::Result<()> {
        // SAFETY: Handle vlastní tato instance.
        let result = unsafe { (self.functions.accumulator_reset)(self.pointer()) };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::other("NativeCore odmítl reset accumulatoru"))
        }
    }

    pub(crate) fn add(&mut self, pid: i32, name: &str, cpu: f64, observed: bool) -> io::Result<()> {
        let name = utf16(name);
        // SAFETY: Handle vlastní tato instance a name žije po celé dobu volání.
        let result = unsafe {
            (self.functions.accumulator_add)(
                self.pointer(),
                pid,
                name.as_ptr(),
                name.len() as u32,
                cpu,
                u8::from(observed),
            )
        };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::other(
                "NativeCore odmítl process accumulator záznam",
            ))
        }
    }

    pub(crate) fn total(&mut self) -> io::Result<f64> {
        let mut total = f64::NAN;
        // SAFETY: Handle vlastní tato instance a total ukazuje na platnou lokální f64.
        let result = unsafe { (self.functions.accumulator_total)(self.pointer(), &mut total) };
        if result == 1 {
            Ok(total)
        } else {
            Err(io::Error::other("NativeCore nevrátil accumulator total"))
        }
    }
}

impl Drop for Accumulator {
    fn drop(&mut self) {
        // SAFETY: Handle vlastní tato instance a je uvolněn právě jednou.
        unsafe { (self.functions.accumulator_destroy)(self.pointer()) };
    }
}

pub(crate) struct DeniedCpuCache {
    pub(crate) handle: isize,
    pub(crate) functions: Functions,
}

impl DeniedCpuCache {
    pub(crate) fn new(functions: Functions) -> io::Result<Self> {
        // SAFETY: Export vytváří vlastněný native handle bez argumentů.
        let handle = unsafe { (functions.denied_create)() };
        if handle.is_null() {
            return Err(io::Error::other("NativeCore nevytvořil denied CPU cache"));
        }
        Ok(Self {
            handle: handle as isize,
            functions,
        })
    }

    pub(crate) fn pointer(&self) -> *mut c_void {
        self.handle as *mut c_void
    }

    pub(crate) fn begin_cycle(&mut self, now_ticks: i64) -> io::Result<()> {
        // SAFETY: Handle vlastní tato instance.
        let result = unsafe { (self.functions.denied_begin)(self.pointer(), now_ticks) };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::other("NativeCore odmítl denied CPU cycle"))
        }
    }

    pub(crate) fn should_skip(
        &mut self,
        pid: i32,
        name: &str,
        foreground_pid: i32,
    ) -> io::Result<bool> {
        // SAFETY: Handle vlastní tato instance.
        let state = unsafe { (self.functions.denied_probe)(self.pointer(), pid, foreground_pid) };
        match state {
            0 => Ok(false),
            1 => {
                let name = utf16(name);
                // SAFETY: Handle vlastní tato instance a name žije po celé dobu volání.
                let result = unsafe {
                    (self.functions.denied_confirm)(
                        self.pointer(),
                        pid,
                        name.as_ptr(),
                        name.len() as u32,
                    )
                };
                match result {
                    0 => Ok(false),
                    1 => Ok(true),
                    _ => Err(io::Error::other("Neplatný denied CPU name verdict")),
                }
            }
            _ => Err(io::Error::other("Neplatný denied CPU probe verdict")),
        }
    }
}

impl Drop for DeniedCpuCache {
    fn drop(&mut self) {
        // SAFETY: Handle vlastní tato instance a je uvolněn právě jednou.
        unsafe { (self.functions.denied_destroy)(self.pointer()) };
    }
}

#[derive(Clone, Debug)]
pub(crate) struct Sample {
    pub(crate) ticks: i64,
    pub(crate) cpu: f64,
    pub(crate) memory: f64,
    pub(crate) delay: f64,
    pub(crate) fixed_work: f64,
    pub(crate) foreground: f64,
    pub(crate) temperature: Option<f64>,
    pub(crate) workload: String,
    pub(crate) valid: bool,
    pub(crate) reason: String,
}

impl Sample {
    pub(crate) fn invalid(ticks: i64, cpu: f64, memory: f64, reason: impl Into<String>) -> Self {
        Self {
            ticks,
            cpu,
            memory,
            delay: f64::NAN,
            fixed_work: f64::NAN,
            foreground: f64::NAN,
            temperature: None,
            workload: String::new(),
            valid: false,
            reason: reason.into(),
        }
    }
}

pub(crate) struct FfiSample {
    pub(crate) value: PerformanceSample,
    // Drží UTF-16 buffer živý po celou dobu FFI volání ukazatelem v `value`.
    pub(crate) _workload: Vec<u16>,
}

impl FfiSample {
    pub(crate) fn new(sample: &Sample) -> Self {
        let workload = utf16(&sample.workload);
        let value = PerformanceSample {
            ticks: sample.ticks,
            cpu: sample.cpu,
            memory: sample.memory,
            delay: sample.delay,
            fixed_work: sample.fixed_work,
            foreground: sample.foreground,
            temperature: sample.temperature.unwrap_or(0.0),
            workload: workload.as_ptr(),
            workload_len: workload.len() as u32,
            valid: u8::from(sample.valid),
            temperature_present: u8::from(sample.temperature.is_some()),
        };
        Self {
            value,
            _workload: workload,
        }
    }
}

pub(crate) fn ffi_window(samples: &[Sample]) -> Vec<FfiSample> {
    samples.iter().map(FfiSample::new).collect()
}

pub(crate) fn ffi_values(samples: &[FfiSample]) -> Vec<PerformanceSample> {
    samples.iter().map(|sample| sample.value).collect()
}

pub(crate) struct Probe {
    pub(crate) functions: Functions,
    pub(crate) history: ProcessHistory,
    pub(crate) accumulator: Accumulator,
    pub(crate) denied: DeniedCpuCache,
    pub(crate) processors: i32,
    pub(crate) previous_idle: u64,
    pub(crate) previous_total: u64,
    pub(crate) previous_ticks: i64,
    pub(crate) previous_cpu_readable: bool,
    pub(crate) fixed_work_warmed: bool,
}

impl Probe {
    pub(crate) fn new(functions: Functions, processors: i32) -> io::Result<Self> {
        Ok(Self {
            history: ProcessHistory::new(functions)?,
            accumulator: Accumulator::new(functions)?,
            denied: DeniedCpuCache::new(functions)?,
            functions,
            processors,
            previous_idle: 0,
            previous_total: 0,
            previous_ticks: 0,
            previous_cpu_readable: false,
            fixed_work_warmed: false,
        })
    }

    pub(crate) fn sample(&mut self, cancellation: &CancellationToken) -> SampleOutcome {
        if cancellation.is_cancelled() {
            return SampleOutcome::Cancelled;
        }
        match self.sample_core(cancellation) {
            Ok(sample) => SampleOutcome::Sample(sample),
            Err(error)
                if error.kind() == io::ErrorKind::Interrupted || cancellation.is_cancelled() =>
            {
                SampleOutcome::Cancelled
            }
            Err(_) => SampleOutcome::Failed,
        }
    }

    pub(crate) fn sample_core(&mut self, cancellation: &CancellationToken) -> io::Result<Sample> {
        let now_ticks = DotNetDateTime::utc_now().ticks();
        let times = self.functions.read_system_times();
        let native_cpu_readable = times.is_ok();
        let (idle, kernel, user) = times.unwrap_or((0, 0, 0));
        let total = kernel.saturating_add(user);
        let warmed = native_cpu_readable
            && self.functions.cpu_comparable(
                self.previous_cpu_readable,
                self.previous_ticks,
                now_ticks,
                self.previous_total,
                total,
                self.previous_idle,
                idle,
            )?;
        let elapsed_ticks = now_ticks.saturating_sub(self.previous_ticks);
        let cpu = self.functions.cpu_percent(
            warmed,
            idle,
            self.previous_idle,
            total,
            self.previous_total,
        );
        self.previous_idle = idle;
        self.previous_total = total;
        self.previous_ticks = now_ticks;
        self.previous_cpu_readable = native_cpu_readable;

        let memory_read = self.functions.read_physical_memory();
        let (memory_readable, used_memory) = match memory_read {
            Ok((total, available)) => (
                true,
                self.functions
                    .used_memory_mb(total, available)
                    .unwrap_or(None),
            ),
            Err(_) => (false, None),
        };
        let memory = used_memory.unwrap_or(f64::NAN);
        let memory_valid = used_memory.is_some();
        let foreground_before = self.functions.read_foreground()?.unwrap_or((0, 0));

        let (rows, preparation_id) = match self.history.snapshot() {
            Ok(value) => value,
            Err(_) => {
                return Ok(Sample::invalid(
                    now_ticks,
                    cpu,
                    memory,
                    "NativeCore process CPU snapshot unavailable",
                ));
            }
        };
        let foreground_name = rows
            .iter()
            .find(|row| foreground_before.1 > 0 && row.pid == foreground_before.1)
            .map(|row| row.name.clone())
            .filter(|name| !name.trim().is_empty());
        let foreground_found = foreground_name.is_some();
        let foreground_name = foreground_name.unwrap_or_default();
        let mut retained = vec![0_u8; rows.len().div_ceil(8)];
        let mut foreground_cpu = 0.0_f64;
        let mut accumulator_valid = self.accumulator.reset().is_ok();
        self.denied.begin_cycle(now_ticks)?;

        for (index, row) in rows.iter().enumerate() {
            if cancellation.is_cancelled() {
                return Err(io::Error::new(
                    io::ErrorKind::Interrupted,
                    "EPP sampler canceled",
                ));
            }
            if self
                .denied
                .should_skip(row.pid, &row.name, foreground_before.1)?
            {
                continue;
            }
            if row.status & 2 == 0 {
                continue;
            }
            retained[index / 8] |= 1_u8 << (index % 8);
            let current = (row.cpu_ticks.min(i64::MAX as u64)) as i64;
            if row.previous_cpu_ticks < 0 || current <= row.previous_cpu_ticks {
                continue;
            }
            let process_cpu = self.functions.process_cpu(
                current - row.previous_cpu_ticks,
                elapsed_ticks,
                self.processors,
            );
            if accumulator_valid {
                let name = utf16(&row.name);
                // SAFETY: name je platný UTF-16 buffer po celou dobu čistého query.
                let observed = unsafe {
                    (self.functions.candidate_query)(
                        3,
                        name.as_ptr(),
                        name.len() as u32,
                        std::ptr::null(),
                        0,
                    )
                } == 1;
                if self
                    .accumulator
                    .add(row.pid, &row.name, process_cpu, observed)
                    .is_err()
                {
                    accumulator_valid = false;
                }
            }
            if foreground_found && names_equal(&row.name, &foreground_name) {
                foreground_cpu += process_cpu;
            }
        }

        let accumulator_total = if accumulator_valid {
            self.accumulator.total().ok()
        } else {
            None
        };
        accumulator_valid = accumulator_valid && accumulator_total.is_some();
        if self
            .history
            .commit(preparation_id, &retained, rows.len())
            .is_err()
        {
            return Ok(Sample::invalid(
                now_ticks,
                cpu,
                memory,
                "NativeCore process CPU history commit unavailable",
            ));
        }
        let foreground_after_enumeration = self.functions.read_foreground()?.unwrap_or((0, 0));
        let total_cpu = accumulator_total.unwrap_or(f64::NAN);
        // SAFETY: Čistá coverage politika nepřebírá ukazatele.
        let coverage = unsafe {
            (self.functions.sample_coverage)(
                u8::from(warmed),
                u8::from(native_cpu_readable),
                u8::from(memory_readable),
                u8::from(memory_valid),
                u8::from(accumulator_valid),
                cpu,
                total_cpu,
            )
        };
        if !(0..=4).contains(&coverage) {
            return Err(io::Error::other("Neplatný sample coverage verdict"));
        }
        if coverage != 0 {
            return Ok(Sample::invalid(
                now_ticks,
                cpu,
                memory,
                self.functions.coverage_reason(coverage),
            ));
        }

        let schedule_started = Instant::now();
        match cancellation.wait_or_timeout(Duration::from_millis(20)) {
            WaitOutcome::Cancelled => {
                return Err(io::Error::new(
                    io::ErrorKind::Interrupted,
                    "EPP scheduler probe canceled",
                ));
            }
            WaitOutcome::TimedOut => {}
        }
        let delay = (schedule_started.elapsed().as_secs_f64() * 1000.0 - 20.0).max(0.0);
        let work_started = Instant::now();
        self.functions.run_fixed_work()?;
        let fixed_work = work_started.elapsed().as_secs_f64() * 1000.0;
        let mut valid = true;
        let mut reason = String::new();
        if !self.fixed_work_warmed {
            self.fixed_work_warmed = true;
            valid = false;
            reason = "Fixed-work measurement requires warm-up".to_owned();
        }

        let foreground_after_probe = self.functions.read_foreground()?.unwrap_or((0, 0));
        let foreground_comparable = self.functions.foreground_comparable(
            foreground_before,
            foreground_after_enumeration,
            foreground_found,
            &foreground_name,
            foreground_cpu,
        )? && self.functions.foreground_comparable(
            foreground_before,
            foreground_after_probe,
            foreground_found,
            &foreground_name,
            foreground_cpu,
        )?;
        if !foreground_comparable {
            valid = false;
            reason = "Foreground process/window or CPU evidence changed".to_owned();
        }
        let workload = if foreground_comparable {
            format!("{}:{}", foreground_before.1, foreground_name)
        } else {
            String::new()
        };
        let temperature = read_runtime_temperature()
            .and_then(|status| {
                self.functions
                    .fresh_temperature(now_ticks, status.updated_utc.ticks(), status.temperature_c)
                    .ok()
            })
            .flatten();

        Ok(Sample {
            ticks: now_ticks,
            cpu,
            memory,
            delay,
            fixed_work,
            foreground: if foreground_comparable {
                foreground_cpu
            } else {
                f64::NAN
            },
            temperature,
            workload,
            valid,
            reason,
        })
    }
}

pub(crate) enum SampleOutcome {
    Sample(Sample),
    Cancelled,
    Failed,
}
