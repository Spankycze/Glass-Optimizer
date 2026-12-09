use std::mem::{offset_of, size_of};
use std::panic::catch_unwind;

#[repr(transparent)]
pub struct AdaptiveProcessSampleMetricWindowHandle(*mut MetricWindow);

#[derive(Default)]
struct MetricWindow {
    scans: i32,
    sum_ms: f64,
    min_ms: f64,
    max_ms: f64,
    sum_allocated: i64,
    max_allocated: i64,
    sum_processes: i64,
    max_processes: i32,
    sum_threads: i64,
    max_threads: i32,
    name_reads: i64,
    reused_names: i64,
    native_working_set_reads: i64,
    cache_hits: i64,
    refreshes: i32,
    duplicates_skipped: i64,
    cpu_native_reads: i64,
    cpu_access_denied: i64,
    cpu_denied_skipped: i64,
}

struct MetricSample {
    wall_ms: f64,
    allocated_b: i64,
    process_count: i32,
    thread_count: i32,
    native_name_reads: i32,
    reused_names: i32,
    native_working_set_reads: i32,
    cache_hits: i32,
    refreshed: u8,
    duplicate_candidates_skipped: i32,
    native_cpu_read_attempts: i32,
    cpu_access_denied: i32,
    suppressed_denied_cpu_reads: i32,
}

impl MetricSample {
    fn is_accepted(&self) -> bool {
        self.wall_ms.is_finite()
            && self.wall_ms >= 0.0
            && self.refreshed <= 1
            && self.counts().into_iter().all(|count| count >= 0)
    }

    fn counts(&self) -> [i64; 11] {
        [
            self.allocated_b,
            i64::from(self.process_count),
            i64::from(self.thread_count),
            i64::from(self.native_name_reads),
            i64::from(self.reused_names),
            i64::from(self.native_working_set_reads),
            i64::from(self.cache_hits),
            i64::from(self.duplicate_candidates_skipped),
            i64::from(self.native_cpu_read_attempts),
            i64::from(self.cpu_access_denied),
            i64::from(self.suppressed_denied_cpu_reads),
        ]
    }
}

#[derive(Default)]
struct WindowSnapshot {
    scans: i32,
    mean_ms: f64,
    min_ms: f64,
    max_ms: f64,
    mean_allocated_b: f64,
    max_allocated_b: i64,
    mean_processes: f64,
    max_processes: i32,
    mean_threads: f64,
    max_threads: i32,
    native_name_reads: i64,
    reused_names: i64,
    native_working_set_reads: i64,
    working_set_cache_hits: i64,
    working_set_refreshes: i32,
    duplicate_candidates_skipped: i64,
    native_cpu_read_attempts: i64,
    cpu_access_denied: i64,
    suppressed_denied_cpu_reads: i64,
}

#[repr(C)]
#[derive(Default)]
pub struct AdaptiveProcessSampleMetricSnapshot {
    pub scans: i32,
    pub mean_ms: f64,
    pub min_ms: f64,
    pub max_ms: f64,
    pub mean_allocated_b: f64,
    pub max_allocated_b: i64,
    pub mean_processes: f64,
    pub max_processes: i32,
    pub mean_threads: f64,
    pub max_threads: i32,
    pub native_name_reads: i64,
    pub reused_names: i64,
    pub native_working_set_reads: i64,
    pub working_set_cache_hits: i64,
    pub working_set_refreshes: i32,
    pub duplicate_candidates_skipped: i64,
    pub native_cpu_read_attempts: i64,
    pub cpu_access_denied: i64,
    pub suppressed_denied_cpu_reads: i64,
}

const _: () = assert!(size_of::<AdaptiveProcessSampleMetricSnapshot>() == 152);
const _: () = assert!(offset_of!(AdaptiveProcessSampleMetricSnapshot, native_name_reads) == 80);
const _: () =
    assert!(offset_of!(AdaptiveProcessSampleMetricSnapshot, working_set_refreshes) == 112);
const _: () = assert!(
    offset_of!(
        AdaptiveProcessSampleMetricSnapshot,
        suppressed_denied_cpu_reads
    ) == 144
);

impl From<WindowSnapshot> for AdaptiveProcessSampleMetricSnapshot {
    fn from(value: WindowSnapshot) -> Self {
        Self {
            scans: value.scans,
            mean_ms: value.mean_ms,
            min_ms: value.min_ms,
            max_ms: value.max_ms,
            mean_allocated_b: value.mean_allocated_b,
            max_allocated_b: value.max_allocated_b,
            mean_processes: value.mean_processes,
            max_processes: value.max_processes,
            mean_threads: value.mean_threads,
            max_threads: value.max_threads,
            native_name_reads: value.native_name_reads,
            reused_names: value.reused_names,
            native_working_set_reads: value.native_working_set_reads,
            working_set_cache_hits: value.working_set_cache_hits,
            working_set_refreshes: value.working_set_refreshes,
            duplicate_candidates_skipped: value.duplicate_candidates_skipped,
            native_cpu_read_attempts: value.native_cpu_read_attempts,
            cpu_access_denied: value.cpu_access_denied,
            suppressed_denied_cpu_reads: value.suppressed_denied_cpu_reads,
        }
    }
}

impl MetricWindow {
    fn add(&mut self, sample: MetricSample) -> bool {
        if !sample.is_accepted() {
            return false;
        }
        self.record_latency(&sample);
        self.record_counts(&sample);
        true
    }

    fn record_latency(&mut self, sample: &MetricSample) {
        self.min_ms = if self.scans == 0 {
            sample.wall_ms
        } else {
            dotnet_min(self.min_ms, sample.wall_ms)
        };
        self.max_ms = dotnet_max(self.max_ms, sample.wall_ms);
        self.scans = self.scans.wrapping_add(1);
        self.sum_ms += sample.wall_ms;
    }

    fn record_counts(&mut self, sample: &MetricSample) {
        self.sum_allocated = self.sum_allocated.wrapping_add(sample.allocated_b);
        self.max_allocated = self.max_allocated.max(sample.allocated_b);
        self.sum_processes = self
            .sum_processes
            .wrapping_add(i64::from(sample.process_count));
        self.max_processes = self.max_processes.max(sample.process_count);
        self.sum_threads = self
            .sum_threads
            .wrapping_add(i64::from(sample.thread_count));
        self.max_threads = self.max_threads.max(sample.thread_count);
        self.name_reads = self
            .name_reads
            .wrapping_add(i64::from(sample.native_name_reads));
        self.reused_names = self
            .reused_names
            .wrapping_add(i64::from(sample.reused_names));
        self.native_working_set_reads = self
            .native_working_set_reads
            .wrapping_add(i64::from(sample.native_working_set_reads));
        self.cache_hits = self.cache_hits.wrapping_add(i64::from(sample.cache_hits));
        if sample.refreshed == 1 {
            self.refreshes = self.refreshes.wrapping_add(1);
        }
        self.duplicates_skipped = self
            .duplicates_skipped
            .wrapping_add(i64::from(sample.duplicate_candidates_skipped));
        self.cpu_native_reads = self
            .cpu_native_reads
            .wrapping_add(i64::from(sample.native_cpu_read_attempts));
        self.cpu_access_denied = self
            .cpu_access_denied
            .wrapping_add(i64::from(sample.cpu_access_denied));
        self.cpu_denied_skipped = self
            .cpu_denied_skipped
            .wrapping_add(i64::from(sample.suppressed_denied_cpu_reads));
    }

    fn read(&self) -> WindowSnapshot {
        if self.scans == 0 {
            return WindowSnapshot::default();
        }
        WindowSnapshot {
            scans: self.scans,
            mean_ms: self.sum_ms / f64::from(self.scans),
            min_ms: self.min_ms,
            max_ms: self.max_ms,
            mean_allocated_b: self.sum_allocated as f64 / f64::from(self.scans),
            max_allocated_b: self.max_allocated,
            mean_processes: self.sum_processes as f64 / f64::from(self.scans),
            max_processes: self.max_processes,
            mean_threads: self.sum_threads as f64 / f64::from(self.scans),
            max_threads: self.max_threads,
            native_name_reads: self.name_reads,
            reused_names: self.reused_names,
            native_working_set_reads: self.native_working_set_reads,
            working_set_cache_hits: self.cache_hits,
            working_set_refreshes: self.refreshes,
            duplicate_candidates_skipped: self.duplicates_skipped,
            native_cpu_read_attempts: self.cpu_native_reads,
            cpu_access_denied: self.cpu_access_denied,
            suppressed_denied_cpu_reads: self.cpu_denied_skipped,
        }
    }

    fn take_and_reset(&mut self) -> WindowSnapshot {
        let snapshot = self.read();
        *self = MetricWindow::default();
        snapshot
    }
}

// Rust's tie behavior differs from .NET when the operands are signed zeros.
fn dotnet_min(left: f64, right: f64) -> f64 {
    if left == 0.0 && right == 0.0 {
        f64::from_bits(left.to_bits() | right.to_bits())
    } else {
        left.min(right)
    }
}

fn dotnet_max(left: f64, right: f64) -> f64 {
    if left == 0.0 && right == 0.0 {
        f64::from_bits(left.to_bits() & right.to_bits())
    } else {
        left.max(right)
    }
}

#[no_mangle]
pub extern "C" fn spanky_adaptive_process_sample_metric_window_create(
) -> *mut AdaptiveProcessSampleMetricWindowHandle {
    catch_unwind(|| {
        Box::into_raw(Box::new(MetricWindow::default()))
            .cast::<AdaptiveProcessSampleMetricWindowHandle>()
    })
    .unwrap_or(std::ptr::null_mut())
}

/// # Safety
/// `handle` must be null or a live pointer returned by
/// `spanky_adaptive_process_sample_metric_window_create`, freed exactly once.
#[no_mangle]
pub unsafe extern "C" fn spanky_adaptive_process_sample_metric_window_destroy(
    handle: *mut AdaptiveProcessSampleMetricWindowHandle,
) {
    let _ = catch_unwind(|| {
        if handle.is_null() || !handle.is_aligned() {
            return;
        }
        // SAFETY: the caller guarantees the live allocation from create.
        drop(Box::from_raw(handle.cast::<MetricWindow>()));
    });
}

/// # Safety
/// `handle` must be a live pointer returned by create. `refreshed` must be 0 or 1.
#[no_mangle]
pub unsafe extern "C" fn spanky_adaptive_process_sample_metric_window_add(
    handle: *mut AdaptiveProcessSampleMetricWindowHandle,
    wall_ms: f64,
    allocated_b: i64,
    process_count: i32,
    thread_count: i32,
    native_name_reads: i32,
    reused_names: i32,
    native_working_set_reads: i32,
    cache_hits: i32,
    refreshed: u8,
    duplicate_candidates_skipped: i32,
    native_cpu_read_attempts: i32,
    cpu_access_denied: i32,
    suppressed_denied_cpu_reads: i32,
) -> i32 {
    catch_unwind(|| {
        if handle.is_null() || !handle.is_aligned() {
            return 0;
        }
        // SAFETY: the caller guarantees a live MetricWindow allocation.
        let state = &mut *handle.cast::<MetricWindow>();
        i32::from(state.add(MetricSample {
            wall_ms,
            allocated_b,
            process_count,
            thread_count,
            native_name_reads,
            reused_names,
            native_working_set_reads,
            cache_hits,
            refreshed,
            duplicate_candidates_skipped,
            native_cpu_read_attempts,
            cpu_access_denied,
            suppressed_denied_cpu_reads,
        }))
    })
    .unwrap_or(0)
}

/// # Safety
/// `handle` must be live. `output` must point to one writable, aligned snapshot.
#[no_mangle]
pub unsafe extern "C" fn spanky_adaptive_process_sample_metric_window_read(
    handle: *const AdaptiveProcessSampleMetricWindowHandle,
    output: *mut AdaptiveProcessSampleMetricSnapshot,
) -> i32 {
    catch_unwind(|| {
        if handle.is_null() || !handle.is_aligned() || output.is_null() || !output.is_aligned() {
            return 0;
        }
        // SAFETY: the caller guarantees a live MetricWindow allocation.
        let state = &*handle.cast::<MetricWindow>();
        // SAFETY: output was validated as writable and aligned for this call.
        output.write(state.read().into());
        1
    })
    .unwrap_or(0)
}

/// # Safety
/// `handle` must be live. `output` must point to one writable, aligned snapshot.
#[no_mangle]
pub unsafe extern "C" fn spanky_adaptive_process_sample_metric_window_take_and_reset(
    handle: *mut AdaptiveProcessSampleMetricWindowHandle,
    output: *mut AdaptiveProcessSampleMetricSnapshot,
) -> i32 {
    catch_unwind(|| {
        if handle.is_null() || !handle.is_aligned() || output.is_null() || !output.is_aligned() {
            return 0;
        }
        // SAFETY: the caller guarantees a live MetricWindow allocation.
        let state = &mut *handle.cast::<MetricWindow>();
        // SAFETY: output was validated as writable and aligned for this call.
        output.write(state.take_and_reset().into());
        1
    })
    .unwrap_or(0)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn sample(wall_ms: f64, refreshed: u8) -> MetricSample {
        MetricSample {
            wall_ms,
            allocated_b: 100,
            process_count: 2,
            thread_count: 5,
            native_name_reads: 1,
            reused_names: 3,
            native_working_set_reads: 2,
            cache_hits: 4,
            refreshed,
            duplicate_candidates_skipped: 6,
            native_cpu_read_attempts: 7,
            cpu_access_denied: 8,
            suppressed_denied_cpu_reads: 9,
        }
    }

    #[test]
    fn add_accumulates_latency_and_counters() {
        let mut window = MetricWindow::default();
        assert!(window.add(sample(10.0, 0)));
        assert!(window.add(sample(4.0, 1)));

        let snapshot = window.read();
        assert_eq!(snapshot.scans, 2);
        assert_eq!(snapshot.min_ms, 4.0);
        assert_eq!(snapshot.max_ms, 10.0);
        assert_eq!(snapshot.mean_ms, 7.0);
        assert_eq!(snapshot.mean_allocated_b, 100.0);
        assert_eq!(snapshot.max_allocated_b, 100);
        assert_eq!(snapshot.mean_processes, 2.0);
        assert_eq!(snapshot.max_processes, 2);
        assert_eq!(snapshot.mean_threads, 5.0);
        assert_eq!(snapshot.max_threads, 5);
        assert_eq!(snapshot.native_name_reads, 2);
        assert_eq!(snapshot.reused_names, 6);
        assert_eq!(snapshot.native_working_set_reads, 4);
        assert_eq!(snapshot.working_set_cache_hits, 8);
        assert_eq!(snapshot.working_set_refreshes, 1);
        assert_eq!(snapshot.duplicate_candidates_skipped, 12);
        assert_eq!(snapshot.native_cpu_read_attempts, 14);
        assert_eq!(snapshot.cpu_access_denied, 16);
        assert_eq!(snapshot.suppressed_denied_cpu_reads, 18);
    }

    #[test]
    fn add_rejects_invalid_samples_without_touching_state() {
        let rejected = [
            ("nan wall", sample(f64::NAN, 0)),
            ("infinite wall", sample(f64::INFINITY, 0)),
            ("negative wall", sample(-1.0, 0)),
            (
                "negative allocated",
                MetricSample {
                    allocated_b: -1,
                    ..sample(1.0, 0)
                },
            ),
            (
                "negative processes",
                MetricSample {
                    process_count: -1,
                    ..sample(1.0, 0)
                },
            ),
            (
                "negative threads",
                MetricSample {
                    thread_count: -1,
                    ..sample(1.0, 0)
                },
            ),
            (
                "negative name reads",
                MetricSample {
                    native_name_reads: -1,
                    ..sample(1.0, 0)
                },
            ),
            (
                "negative reused names",
                MetricSample {
                    reused_names: -1,
                    ..sample(1.0, 0)
                },
            ),
            (
                "negative working set reads",
                MetricSample {
                    native_working_set_reads: -1,
                    ..sample(1.0, 0)
                },
            ),
            (
                "negative cache hits",
                MetricSample {
                    cache_hits: -1,
                    ..sample(1.0, 0)
                },
            ),
            ("refreshed above one", sample(1.0, 2)),
            (
                "negative duplicates",
                MetricSample {
                    duplicate_candidates_skipped: -1,
                    ..sample(1.0, 0)
                },
            ),
            (
                "negative cpu attempts",
                MetricSample {
                    native_cpu_read_attempts: -1,
                    ..sample(1.0, 0)
                },
            ),
            (
                "negative cpu denied",
                MetricSample {
                    cpu_access_denied: -1,
                    ..sample(1.0, 0)
                },
            ),
            (
                "negative suppressed",
                MetricSample {
                    suppressed_denied_cpu_reads: -1,
                    ..sample(1.0, 0)
                },
            ),
        ];

        let mut window = MetricWindow::default();
        for (label, value) in rejected {
            assert!(!window.add(value), "{label}");
        }
        let empty = window.read();
        assert_eq!(empty.scans, 0);
        assert_eq!(empty.max_ms, 0.0);

        assert!(window.add(sample(2.0, 0)));
        let snapshot = window.read();
        assert_eq!(snapshot.scans, 1);
        assert_eq!(snapshot.min_ms, 2.0);
    }

    #[test]
    fn take_and_reset_clears_window() {
        let mut window = MetricWindow::default();
        assert!(window.add(sample(2.0, 1)));

        let snapshot = window.take_and_reset();
        assert_eq!(snapshot.scans, 1);
        assert_eq!(snapshot.working_set_refreshes, 1);

        let empty = window.read();
        assert_eq!(empty.scans, 0);
        assert_eq!(empty.working_set_refreshes, 0);
        assert_eq!(empty.max_ms, 0.0);
    }

    #[test]
    fn signed_zero_ties_follow_dotnet_min_max() {
        let mut window = MetricWindow::default();
        assert!(window.add(sample(-0.0, 0)));
        assert!(window.add(sample(0.0, 0)));

        let snapshot = window.read();
        assert_eq!(snapshot.min_ms.to_bits(), (-0.0f64).to_bits());
        assert_eq!(snapshot.max_ms.to_bits(), 0.0f64.to_bits());
    }
}
