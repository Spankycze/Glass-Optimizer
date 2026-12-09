use super::*;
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

pub(super) fn round_to(value: f64, digits: i32) -> f64 {
    if !value.is_finite() {
        return value;
    }
    let factor = 10_f64.powi(digits);
    (value * factor).round_ties_even() / factor
}
