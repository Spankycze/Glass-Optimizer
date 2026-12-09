use std::fs::File;
use std::io::{self, Read};
use std::time::{Duration, Instant};

use crate::adaptive_power_types::{AdaptivePowerRuntimeStatus, PerformanceSample};
use crate::cancel::{CancellationToken, WaitOutcome};
use crate::paths;
use crate::time::DotNetDateTime;

use super::functions::Functions;
use super::system::{Accumulator, DeniedCpuCache, ProcessHistory};
use super::{utf16, MAX_STORE_BYTES};

#[derive(Clone, Debug)]
pub(super) struct Sample {
    pub(super) ticks: i64,
    pub(super) cpu: f64,
    pub(super) memory: f64,
    pub(super) delay: f64,
    pub(super) fixed_work: f64,
    pub(super) foreground: f64,
    pub(super) temperature: Option<f64>,
    pub(super) workload: String,
    pub(super) valid: bool,
    pub(super) reason: String,
}

impl Sample {
    pub(super) fn invalid(ticks: i64, cpu: f64, memory: f64, reason: impl Into<String>) -> Self {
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

pub(super) struct FfiSample {
    pub(super) value: PerformanceSample,
    // Drží UTF-16 buffer živý po celou dobu FFI volání ukazatelem v `value`.
    _workload: Vec<u16>,
}

impl FfiSample {
    pub(super) fn new(sample: &Sample) -> Self {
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

pub(super) fn ffi_window(samples: &[Sample]) -> Vec<FfiSample> {
    samples.iter().map(FfiSample::new).collect()
}

pub(super) fn ffi_values(samples: &[FfiSample]) -> Vec<PerformanceSample> {
    samples.iter().map(|sample| sample.value).collect()
}

pub(super) struct Probe {
    functions: Functions,
    history: ProcessHistory,
    accumulator: Accumulator,
    denied: DeniedCpuCache,
    processors: i32,
    previous_idle: u64,
    previous_total: u64,
    previous_ticks: i64,
    previous_cpu_readable: bool,
    fixed_work_warmed: bool,
}

impl Probe {
    pub(super) fn new(functions: Functions, processors: i32) -> io::Result<Self> {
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

    pub(super) fn sample(&mut self, cancellation: &CancellationToken) -> SampleOutcome {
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

    fn sample_core(&mut self, cancellation: &CancellationToken) -> io::Result<Sample> {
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

pub(super) enum SampleOutcome {
    Sample(Sample),
    Cancelled,
    Failed,
}

pub(super) fn names_equal(left: &str, right: &str) -> bool {
    left.eq_ignore_ascii_case(right)
        || left
            .chars()
            .flat_map(char::to_lowercase)
            .eq(right.chars().flat_map(char::to_lowercase))
}

fn read_runtime_temperature() -> Option<AdaptivePowerRuntimeStatus> {
    let file = File::open(paths::adaptive_power_runtime_path()).ok()?;
    let mut bytes = Vec::new();
    file.take(MAX_STORE_BYTES + 1)
        .read_to_end(&mut bytes)
        .ok()?;
    if bytes.len() as u64 > MAX_STORE_BYTES {
        return None;
    }
    serde_json::from_slice(&bytes).ok()
}
