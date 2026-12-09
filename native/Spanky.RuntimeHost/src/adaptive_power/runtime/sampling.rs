use std::io;
use std::time::{Duration, Instant};

use windows::Win32::System::SystemInformation::GetTickCount;

use super::AdaptivePowerRuntimeService;
use crate::adaptive_power_types::ProcessSample;
use crate::cancel::CancellationToken;
use crate::time::{DotNetDateTime, TICKS_PER_SECOND};

const SAMPLE_METRIC_INTERVAL_TICKS: i64 = 60 * TICKS_PER_SECOND;

#[derive(Default)]
pub(super) struct SampleMetrics {
    pub(super) scans: i32,
    pub(super) cache_reuses: i32,
    pub(super) process_total: i64,
    pub(super) thread_total: i64,
    pub(super) max_processes: i32,
    pub(super) max_threads: i32,
    pub(super) elapsed_ms_total: f64,
    pub(super) max_elapsed_ms: f64,
}

impl SampleMetrics {
    pub(super) fn add(&mut self, sample: &ProcessSample, elapsed: Duration) {
        self.scans = self.scans.saturating_add(1);
        self.process_total = self
            .process_total
            .saturating_add(i64::from(sample.process_count));
        self.thread_total = self
            .thread_total
            .saturating_add(i64::from(sample.thread_count));
        self.max_processes = self.max_processes.max(sample.process_count);
        self.max_threads = self.max_threads.max(sample.thread_count);
        let elapsed_ms = elapsed.as_secs_f64() * 1000.0;
        self.elapsed_ms_total += elapsed_ms;
        self.max_elapsed_ms = self.max_elapsed_ms.max(elapsed_ms);
    }

    pub(super) fn take_summary(&mut self, comparable: bool, representative: bool) -> String {
        let scans = self.scans.max(1);
        let cache = self.cache_reuses;
        let mean_ms = self.elapsed_ms_total / scans as f64;
        let mean_processes = self.process_total as f64 / scans as f64;
        let mean_threads = self.thread_total as f64 / scans as f64;
        let max_ms = self.max_elapsed_ms;
        let max_processes = self.max_processes;
        let max_threads = self.max_threads;
        *self = Self::default();
        format!(
            "Sběr procesů {scans}× (cache {cache}×): průměr {mean_ms:.2} ms, vlákna průměr {mean_threads:.1}, max {max_threads}; max {max_ms:.2} ms; procesů průměr {mean_processes:.1}, max {max_processes}; CPU okno {}, pokrytí {}",
            if comparable { "ověřené" } else { "nový základ" },
            if representative { "dostatečné" } else { "neúplné" },
        )
    }
}

impl AdaptivePowerRuntimeService {
    pub(super) fn user_input_idle(&self) -> bool {
        let Some(last_input) = self.native.read_last_input_tick().ok().flatten() else {
            return false;
        };
        // SAFETY: GetTickCount je čistý dotaz bez argumentů.
        let now = unsafe { GetTickCount() };
        self.native
            .input_idle_confirmed(now, last_input, 60_000.0)
            .unwrap_or(false)
    }

    pub(super) fn sample_process_load(
        &mut self,
        foreground_pid: i32,
        now: DotNetDateTime,
        cancellation: &CancellationToken,
    ) -> io::Result<ProcessSample> {
        let Some(sampler) = self.sampler.as_mut() else {
            return Ok(ProcessSample::default());
        };
        let metric_due = self.last_sample_metric_utc == DotNetDateTime::MIN_VALUE
            || now < self.last_sample_metric_utc
            || now.ticks() - self.last_sample_metric_utc.ticks() >= SAMPLE_METRIC_INTERVAL_TICKS;
        let started = Instant::now();
        let sample = sampler.sample(foreground_pid, cancellation)?;
        self.last_process_sample_utc = sampler.last_process_sample_utc();
        self.sample_metrics.add(&sample, started.elapsed());
        if metric_due {
            self.last_sample_metric_utc = now;
            self.sampler_summary = self.sample_metrics.take_summary(
                self.last_process_sample_utc != DotNetDateTime::MIN_VALUE,
                sample.representative_coverage,
            );
        }
        Ok(sample)
    }
}
