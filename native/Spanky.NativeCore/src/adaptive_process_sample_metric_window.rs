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

fn timing_is_valid(sample: &MetricSample) -> bool {
    sample.wall_ms.is_finite() && sample.wall_ms >= 0.0 && sample.allocated_b >= 0
}

fn name_counts_are_valid(sample: &MetricSample) -> bool {
    sample.process_count >= 0
        && sample.thread_count >= 0
        && sample.native_name_reads >= 0
        && sample.reused_names >= 0
        && sample.native_working_set_reads >= 0
        && sample.cache_hits >= 0
        && sample.refreshed <= 1
}

fn cpu_counts_are_valid(sample: &MetricSample) -> bool {
    sample.duplicate_candidates_skipped >= 0
        && sample.native_cpu_read_attempts >= 0
        && sample.cpu_access_denied >= 0
        && sample.suppressed_denied_cpu_reads >= 0
}

fn sample_is_valid(sample: &MetricSample) -> bool {
    timing_is_valid(sample) && name_counts_are_valid(sample) && cpu_counts_are_valid(sample)
}

impl MetricWindow {
    fn add(&mut self, sample: MetricSample) -> bool {
        if !sample_is_valid(&sample) {
            return false;
        }
        let MetricSample {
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
        } = sample;
        self.min_ms = if self.scans == 0 {
            wall_ms
        } else {
            dotnet_min(self.min_ms, wall_ms)
        };
        self.max_ms = dotnet_max(self.max_ms, wall_ms);
        self.scans = self.scans.wrapping_add(1);
        self.sum_ms += wall_ms;
        self.sum_allocated = self.sum_allocated.wrapping_add(allocated_b);
        self.max_allocated = self.max_allocated.max(allocated_b);
        self.sum_processes = self.sum_processes.wrapping_add(i64::from(process_count));
        self.max_processes = self.max_processes.max(process_count);
        self.sum_threads = self.sum_threads.wrapping_add(i64::from(thread_count));
        self.max_threads = self.max_threads.max(thread_count);
        self.name_reads = self.name_reads.wrapping_add(i64::from(native_name_reads));
        self.reused_names = self.reused_names.wrapping_add(i64::from(reused_names));
        self.native_working_set_reads = self
            .native_working_set_reads
            .wrapping_add(i64::from(native_working_set_reads));
        self.cache_hits = self.cache_hits.wrapping_add(i64::from(cache_hits));
        if refreshed == 1 {
            self.refreshes = self.refreshes.wrapping_add(1);
        }
        self.duplicates_skipped = self
            .duplicates_skipped
            .wrapping_add(i64::from(duplicate_candidates_skipped));
        self.cpu_native_reads = self
            .cpu_native_reads
            .wrapping_add(i64::from(native_cpu_read_attempts));
        self.cpu_access_denied = self
            .cpu_access_denied
            .wrapping_add(i64::from(cpu_access_denied));
        self.cpu_denied_skipped = self
            .cpu_denied_skipped
            .wrapping_add(i64::from(suppressed_denied_cpu_reads));
        true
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
mod tests;
