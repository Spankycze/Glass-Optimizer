use std::collections::HashMap;
use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::net_semantics::ordinal_eq;

const CPU_TICKS_MAX: i64 = i64::MAX;

#[derive(Clone, Copy)]
pub(crate) struct StoredCpuTime {
    ticks: i64,
    creation_time: Option<u64>,
    name_start: u32,
    name_len: u32,
}

#[derive(Default)]
struct CpuTimeMap {
    values: HashMap<i32, StoredCpuTime>,
    names: String,
}

struct PreparedCpuTime {
    pid: i32,
    sample: StoredCpuTime,
}

#[derive(Clone, Copy)]
pub(crate) enum AdaptiveNameSource {
    Current,
    Previous(StoredCpuTime),
}

pub(crate) struct ProcessCpuHistory {
    previous: CpuTimeMap,
    next: CpuTimeMap,
    prepared: Vec<Option<PreparedCpuTime>>,
    preparation_id: u64,
    preparing: bool,
    prepared_valid: bool,
}

impl ProcessCpuHistory {
    fn new() -> Self {
        Self {
            previous: CpuTimeMap::default(),
            next: CpuTimeMap::default(),
            prepared: Vec::new(),
            preparation_id: 0,
            preparing: false,
            prepared_valid: false,
        }
    }

    pub(crate) fn begin_prepare(&mut self) {
        self.next.values.clear();
        self.next.names.clear();
        self.prepared.clear();
        self.preparing = true;
        self.prepared_valid = false;
    }

    pub(crate) fn stage_unreadable(&mut self) {
        if self.preparing {
            self.prepared.push(None);
        }
    }

    fn stage_into(
        next: &mut CpuTimeMap,
        prepared: &mut Vec<Option<PreparedCpuTime>>,
        pid: u32,
        name: &str,
        cpu_ticks: u64,
        creation_time: Option<u64>,
    ) {
        let Some(pid) = i32::try_from(pid).ok() else {
            prepared.push(None);
            return;
        };
        let Ok(name_len) = u32::try_from(name.len()) else {
            prepared.push(None);
            return;
        };
        let Ok(name_start) = u32::try_from(next.names.len()) else {
            prepared.push(None);
            return;
        };
        next.names.push_str(name);
        prepared.push(Some(PreparedCpuTime {
            pid,
            sample: StoredCpuTime {
                ticks: cpu_ticks.min(CPU_TICKS_MAX as u64) as i64,
                creation_time,
                name_start,
                name_len,
            },
        }));
    }

    pub(crate) fn stage(
        &mut self,
        pid: u32,
        name: &str,
        cpu_ticks: u64,
        creation_time: Option<u64>,
    ) {
        if self.preparing {
            Self::stage_into(
                &mut self.next,
                &mut self.prepared,
                pid,
                name,
                cpu_ticks,
                creation_time,
            );
        }
    }

    pub(crate) fn stage_adaptive_source(
        &mut self,
        pid: u32,
        current_name: &str,
        source: AdaptiveNameSource,
        cpu_ticks: u64,
        creation_time: Option<u64>,
    ) {
        if !self.preparing {
            return;
        }
        let name = match source {
            AdaptiveNameSource::Current => current_name,
            AdaptiveNameSource::Previous(sample) => {
                let Some(name) = Self::stored_name(&self.previous.names, sample) else {
                    self.prepared.push(None);
                    return;
                };
                name
            }
        };
        Self::stage_into(
            &mut self.next,
            &mut self.prepared,
            pid,
            name,
            cpu_ticks,
            creation_time,
        );
    }

    pub(crate) fn finish_prepare(&mut self) -> bool {
        self.preparing = false;
        let Some(next_id) = self.preparation_id.checked_add(1) else {
            self.prepared_valid = false;
            return false;
        };
        self.preparation_id = next_id;
        self.prepared_valid = true;
        true
    }

    fn prepared_id(&self) -> Option<u64> {
        self.prepared_valid.then_some(self.preparation_id)
    }

    fn previous_sample(&self, pid: u32, creation_time: Option<u64>) -> Option<StoredCpuTime> {
        let pid = i32::try_from(pid).ok()?;
        let sample = self.previous.values.get(&pid).copied()?;
        match (sample.creation_time, creation_time) {
            (Some(previous), Some(current)) if previous == current => Some(sample),
            _ => None,
        }
    }

    fn stored_name(names: &str, sample: StoredCpuTime) -> Option<&str> {
        let start = sample.name_start as usize;
        let end = start.checked_add(sample.name_len as usize)?;
        names.get(start..end)
    }

    fn previous_name(&self, sample: StoredCpuTime) -> Option<&str> {
        Self::stored_name(&self.previous.names, sample)
    }

    pub(crate) fn previous_cpu_ticks(
        &self,
        pid: u32,
        name: &str,
        creation_time: Option<u64>,
    ) -> Option<i64> {
        let sample = self.previous_sample(pid, creation_time)?;
        let stored_name = self.previous_name(sample)?;
        ordinal_eq(stored_name, name).then_some(sample.ticks)
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "adaptive snapshot policy and process identity stay explicit at the FFI boundary"
    )]
    pub(crate) fn adaptive_source(
        &self,
        pid: u32,
        comparable_window: bool,
        refresh_names: bool,
        foreground_pid: u32,
        cpu_known: bool,
        cpu_ticks: u64,
        creation_time: Option<u64>,
    ) -> (AdaptiveNameSource, i64) {
        let previous = if comparable_window {
            self.previous_sample(pid, creation_time)
        } else {
            None
        };
        let previous_ticks = previous.map_or(-1, |sample| sample.ticks);
        let reused = cpu_known
            && !refresh_names
            && pid != foreground_pid
            && previous.is_some_and(|sample| {
                cpu_ticks >= sample.ticks as u64
                    && self
                        .previous_name(sample)
                        .is_some_and(|name| !name.is_empty())
            });
        let source = if reused {
            previous.map_or(AdaptiveNameSource::Current, AdaptiveNameSource::Previous)
        } else {
            AdaptiveNameSource::Current
        };
        (source, previous_ticks)
    }

    pub(crate) fn adaptive_name<'a>(
        &'a self,
        source: AdaptiveNameSource,
        current_name: &'a str,
    ) -> &'a str {
        match source {
            AdaptiveNameSource::Current => current_name,
            AdaptiveNameSource::Previous(sample) => {
                self.previous_name(sample).unwrap_or(current_name)
            }
        }
    }

    pub(crate) fn reset(&mut self) {
        self.previous.values.clear();
        self.previous.names.clear();
        self.next.values.clear();
        self.next.names.clear();
        self.prepared.clear();
        self.preparing = false;
        self.prepared_valid = false;
    }

    fn commit(&mut self, preparation_id: u64, retained: &[u8], row_count: usize) -> bool {
        if !self.prepared_valid
            || preparation_id != self.preparation_id
            || row_count != self.prepared.len()
            || retained.len() != row_count.div_ceil(8)
        {
            return false;
        }
        let prepared = std::mem::take(&mut self.prepared);
        for (index, sample) in prepared.into_iter().enumerate() {
            if retained[index / 8] & (1u8 << (index % 8)) == 0 {
                continue;
            }
            if let Some(sample) = sample {
                self.next.values.insert(sample.pid, sample.sample);
            }
        }
        std::mem::swap(&mut self.previous, &mut self.next);
        self.prepared_valid = false;
        true
    }
}

#[repr(transparent)]
pub(crate) struct ProcessCpuHistoryHandle(pub(crate) *mut ProcessCpuHistory);

impl Drop for ProcessCpuHistoryHandle {
    fn drop(&mut self) {
        if !self.0.is_null() {
            // SAFETY: This handle exclusively owns the state pointer until it is dropped.
            unsafe { drop(Box::from_raw(self.0)) };
        }
    }
}

/// # Safety
/// `handle` must be null or come from `spanky_process_cpu_history_create` and be destroyed once.
#[no_mangle]
pub unsafe extern "C" fn spanky_process_cpu_history_destroy(handle: *mut ProcessCpuHistoryHandle) {
    let result = catch_unwind(AssertUnwindSafe(|| {
        if handle.is_null() {
            return;
        }
        // SAFETY: The FFI contract transfers ownership of this exact handle to destroy.
        drop(unsafe { Box::from_raw(handle) });
    }));
    let _ = result;
}

#[no_mangle]
pub extern "C" fn spanky_process_cpu_history_create() -> *mut ProcessCpuHistoryHandle {
    catch_unwind(|| {
        let state = Box::into_raw(Box::new(ProcessCpuHistory::new()));
        Box::into_raw(Box::new(ProcessCpuHistoryHandle(state)))
    })
    .unwrap_or(std::ptr::null_mut())
}

/// # Safety
/// `handle` must come from `spanky_process_cpu_history_create`; `buffer` is null for a size query
/// or points to `capacity` writable bytes; `preparation_id` points to one writable `u64`.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_process_cpu_history_snapshot_utf8(
    handle: *mut ProcessCpuHistoryHandle,
    buffer: *mut u8,
    capacity: usize,
    preparation_id: *mut u64,
) -> isize {
    let result = catch_unwind(AssertUnwindSafe(|| {
        if (buffer.is_null() && capacity != 0)
            || handle.is_null()
            || preparation_id.is_null()
            || !(handle as usize).is_multiple_of(std::mem::align_of::<ProcessCpuHistoryHandle>())
            || !(preparation_id as usize).is_multiple_of(std::mem::align_of::<u64>())
        {
            return -1;
        }
        // SAFETY: The non-null aligned handle and output slot remain valid for this call.
        let history = unsafe { &mut *handle };
        // SAFETY: The handle exclusively owns a live state allocation for its entire lifetime.
        let state = unsafe { &mut *history.0 };
        let written =
            unsafe { super::write_process_snapshot(buffer, capacity, 7, Some(state), None, None) };
        // SAFETY: The caller supplied a writable, aligned `u64` slot.
        unsafe {
            *preparation_id = state.prepared_id().unwrap_or(0);
        }
        written
    }));
    result.unwrap_or(-1)
}

/// Clears both generations and invalidates any prepared snapshot.
///
/// # Safety
/// `handle` must be null or come from `spanky_process_cpu_history_create` and be destroyed once.
#[no_mangle]
pub unsafe extern "C" fn spanky_process_cpu_history_reset(
    handle: *mut ProcessCpuHistoryHandle,
) -> i32 {
    let result = catch_unwind(AssertUnwindSafe(|| {
        if handle.is_null()
            || !(handle as usize).is_multiple_of(std::mem::align_of::<ProcessCpuHistoryHandle>())
        {
            return 0;
        }
        // SAFETY: The non-null aligned handle owns a live state allocation.
        let history = unsafe { &mut *handle };
        // SAFETY: The handle exclusively owns the state until it is destroyed.
        let state = unsafe { &mut *history.0 };
        state.reset();
        1
    }));
    result.unwrap_or(0)
}

/// # Safety
/// `handle` must come from `spanky_process_cpu_history_create`; `buffer` is null for a size query
/// or points to `capacity` writable bytes; `preparation_id` points to one writable `u64`.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_adaptive_process_cpu_snapshot_utf8(
    handle: *mut ProcessCpuHistoryHandle,
    buffer: *mut u8,
    capacity: usize,
    comparable_window: u8,
    refresh_names: u8,
    foreground_pid: u32,
    preparation_id: *mut u64,
) -> isize {
    let result = catch_unwind(AssertUnwindSafe(|| {
        if (buffer.is_null() && capacity != 0)
            || handle.is_null()
            || comparable_window > 1
            || refresh_names > 1
            || preparation_id.is_null()
            || !(handle as usize).is_multiple_of(std::mem::align_of::<ProcessCpuHistoryHandle>())
            || !(preparation_id as usize).is_multiple_of(std::mem::align_of::<u64>())
        {
            return -1;
        }
        // SAFETY: The non-null aligned handle and output slot remain valid for this call.
        let history = unsafe { &mut *handle };
        // SAFETY: The handle exclusively owns a live state allocation for its entire lifetime.
        let state = unsafe { &mut *history.0 };
        let policy = super::AdaptiveProcessSnapshotPolicy {
            comparable_window: comparable_window != 0,
            refresh_names: refresh_names != 0,
            foreground_pid,
        };
        let written = unsafe {
            super::write_process_snapshot(buffer, capacity, 8, Some(state), Some(policy), None)
        };
        // SAFETY: The caller supplied a writable, aligned `u64` slot.
        unsafe {
            *preparation_id = state.prepared_id().unwrap_or(0);
        }
        written
    }));
    result.unwrap_or(-1)
}

/// # Safety
/// `handle` must come from `spanky_process_cpu_history_create`; `buffer` is null for a size query
/// or points to `capacity` writable bytes; `preparation_id` points to one writable `u64`.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_adaptive_process_load_summary_binary(
    handle: *mut ProcessCpuHistoryHandle,
    buffer: *mut u8,
    capacity: usize,
    comparable_window: u8,
    refresh_names: u8,
    foreground_pid: i32,
    elapsed_seconds: f64,
    logical_processors: i32,
    preparation_id: *mut u64,
) -> isize {
    let result = catch_unwind(AssertUnwindSafe(|| {
        if (buffer.is_null() && capacity != 0)
            || handle.is_null()
            || comparable_window > 1
            || refresh_names > 1
            || foreground_pid < 0
            || preparation_id.is_null()
            || !(handle as usize).is_multiple_of(std::mem::align_of::<ProcessCpuHistoryHandle>())
            || !(preparation_id as usize).is_multiple_of(std::mem::align_of::<u64>())
        {
            return -1;
        }
        // SAFETY: The non-null aligned handle exclusively owns its live state.
        let history = unsafe { &mut *handle };
        // SAFETY: The handle exclusively owns a live state allocation for its entire lifetime.
        let state = unsafe { &mut *history.0 };
        let mut accumulator =
            match crate::adaptive_process_load::AdaptiveProcessLoadAccumulator::new(
                elapsed_seconds,
                logical_processors,
                foreground_pid,
            ) {
                Ok(accumulator) => accumulator,
                Err(()) => return -1,
            };
        let policy = super::AdaptiveProcessSnapshotPolicy {
            comparable_window: comparable_window != 0,
            refresh_names: refresh_names != 0,
            foreground_pid: foreground_pid as u32,
        };
        let written = unsafe {
            super::write_process_snapshot(
                buffer,
                capacity,
                8,
                Some(state),
                Some(policy),
                Some(&mut accumulator),
            )
        };
        // SAFETY: The caller supplied a writable, aligned `u64` slot.
        unsafe {
            *preparation_id = state.prepared_id().unwrap_or(0);
        }
        written
    }));
    result.unwrap_or(-1)
}

/// # Safety
/// `handle` must come from `spanky_process_cpu_history_create`; `retained` points to
/// `retained_len` readable bytes, or is null only when both lengths are zero.
#[no_mangle]
pub unsafe extern "C" fn spanky_process_cpu_history_commit(
    handle: *mut ProcessCpuHistoryHandle,
    preparation_id: u64,
    retained: *const u8,
    retained_len: u32,
    row_count: u32,
) -> i32 {
    let result = catch_unwind(AssertUnwindSafe(|| {
        if handle.is_null()
            || !(handle as usize).is_multiple_of(std::mem::align_of::<ProcessCpuHistoryHandle>())
            || (retained.is_null() && retained_len != 0)
            || retained_len as usize != (row_count as usize).div_ceil(8)
        {
            return 0;
        }
        // SAFETY: The handle is valid and the caller supplies the exact retained-mask length.
        let history = unsafe { &mut *handle };
        // SAFETY: The handle exclusively owns a live state allocation for its entire lifetime.
        let state = unsafe { &mut *history.0 };
        let retained = if retained_len == 0 {
            &[]
        } else {
            // SAFETY: A non-zero length guarantees a non-null pointer to that many readable bytes.
            unsafe { std::slice::from_raw_parts(retained, retained_len as usize) }
        };
        i32::from(state.commit(preparation_id, retained, row_count as usize))
    }));
    result.unwrap_or(0)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn prepare(history: &mut ProcessCpuHistory, rows: &[(u32, &str, u64)]) -> u64 {
        history.begin_prepare();
        for &(pid, name, ticks) in rows {
            history.stage(pid, name, ticks, Some(1));
        }
        assert!(history.finish_prepare());
        history.preparation_id
    }

    fn mask(rows: usize, retained: &[usize]) -> Vec<u8> {
        let mut value = vec![0u8; rows.div_ceil(8)];
        for &index in retained {
            value[index / 8] |= 1u8 << (index % 8);
        }
        value
    }

    #[test]
    fn matches_pid_creation_time_and_dotnet_ordinal_ignore_case_name() {
        let mut history = ProcessCpuHistory::new();
        let id = prepare(
            &mut history,
            &[(42, "I", 10), (43, "ſ", 20), (44, "K", 30), (45, "ı", 40)],
        );
        assert!(history.commit(id, &mask(4, &[0, 1, 2, 3]), 4));
        assert_eq!(history.previous_cpu_ticks(42, "i", Some(1)), Some(10));
        assert_eq!(history.previous_cpu_ticks(42, "ı", Some(1)), None);
        assert_eq!(history.previous_cpu_ticks(43, "S", Some(1)), Some(20));
        assert_eq!(history.previous_cpu_ticks(44, "k", Some(1)), None);
        assert_eq!(history.previous_cpu_ticks(44, "K", Some(1)), Some(30));
        assert_eq!(history.previous_cpu_ticks(45, "I", Some(1)), None);
        assert_eq!(history.previous_cpu_ticks(45, "ı", Some(1)), Some(40));
        assert_eq!(history.previous_cpu_ticks(42, "other", Some(1)), None);
        assert_eq!(history.previous_cpu_ticks(46, "I", Some(1)), None);
        assert_eq!(history.previous_cpu_ticks(42, "i", Some(2)), None);
        assert_eq!(history.previous_cpu_ticks(42, "i", None), None);
    }

    #[test]
    fn retained_mask_duplicates_and_clamping_match_managed_history() {
        let mut history = ProcessCpuHistory::new();
        let id = prepare(
            &mut history,
            &[
                (7, "first", 1),
                (7, "second", 2),
                (8, "skipped", 3),
                (9, "max", u64::MAX),
            ],
        );
        assert!(history.commit(id, &mask(4, &[0, 1, 3]), 4));
        assert_eq!(history.previous_cpu_ticks(7, "first", Some(1)), None);
        assert_eq!(history.previous_cpu_ticks(7, "second", Some(1)), Some(2));
        assert_eq!(history.previous_cpu_ticks(8, "skipped", Some(1)), None);
        assert_eq!(
            history.previous_cpu_ticks(9, "max", Some(1)),
            Some(i64::MAX)
        );

        history.begin_prepare();
        history.stage(10, "readable", 5, Some(1));
        history.stage_unreadable();
        assert!(history.finish_prepare());
        assert!(history.commit(history.preparation_id, &mask(2, &[0]), 2));
        assert_eq!(history.previous_cpu_ticks(10, "readable", Some(1)), Some(5));
    }

    #[test]
    fn failed_or_uncommitted_prepare_preserves_previous() {
        let mut history = ProcessCpuHistory::new();
        let id = prepare(&mut history, &[(1, "stable", 10)]);
        assert!(history.commit(id, &mask(1, &[0]), 1));
        let stale = prepare(&mut history, &[(1, "stable", 20), (2, "new", 30)]);
        assert!(!history.commit(stale, &mask(2, &[0, 1]), 1));
        assert!(!history.commit(stale, &[0xff, 0xff], 2));
        assert_eq!(history.previous_cpu_ticks(1, "stable", Some(1)), Some(10));
        assert_eq!(history.previous_cpu_ticks(2, "new", Some(1)), None);
        let current = prepare(&mut history, &[(1, "stable", 40)]);
        assert_eq!(history.previous_cpu_ticks(1, "stable", Some(1)), Some(10));
        assert!(history.commit(current, &mask(1, &[0]), 1));
        assert_eq!(history.previous_cpu_ticks(1, "stable", Some(1)), Some(40));
    }

    #[test]
    fn adaptive_name_preserves_reuse_refresh_foreground_and_counter_reset() {
        let mut history = ProcessCpuHistory::new();
        let id = prepare(&mut history, &[(7, "cached", 100)]);
        assert!(history.commit(id, &mask(1, &[0]), 1));

        let (source, previous) = history.adaptive_source(7, true, false, 0, true, 100, Some(1));
        assert_eq!(history.adaptive_name(source, "fresh"), "cached");
        assert_eq!(previous, 100);
        assert!(matches!(source, AdaptiveNameSource::Previous(_)));

        let (source, previous) = history.adaptive_source(7, true, false, 0, true, 99, Some(1));
        assert_eq!(history.adaptive_name(source, "fresh"), "fresh");
        assert_eq!(previous, 100);
        assert!(matches!(source, AdaptiveNameSource::Current));

        for (comparable, refresh, foreground, known) in [
            (false, false, 0, true),
            (true, true, 0, true),
            (true, false, 7, true),
            (true, false, 0, false),
        ] {
            let (source, previous) =
                history.adaptive_source(7, comparable, refresh, foreground, known, 100, Some(1));
            assert_eq!(history.adaptive_name(source, "fresh"), "fresh");
            assert_eq!(previous, if comparable { 100 } else { -1 });
            assert!(matches!(source, AdaptiveNameSource::Current));
        }

        for creation_time in [Some(2), None] {
            let (source, previous) =
                history.adaptive_source(7, true, false, 0, true, 100, creation_time);
            assert_eq!(history.adaptive_name(source, "fresh"), "fresh");
            assert_eq!(previous, -1);
            assert!(matches!(source, AdaptiveNameSource::Current));
        }

        let (source, previous) = history.adaptive_source(8, true, false, 0, true, 100, Some(1));
        assert_eq!(history.adaptive_name(source, "new"), "new");
        assert_eq!(previous, -1);
        assert!(matches!(source, AdaptiveNameSource::Current));
    }

    #[test]
    fn reset_clears_previous_and_invalidates_prepare() {
        let mut history = ProcessCpuHistory::new();
        let id = prepare(&mut history, &[(1, "stable", 10)]);
        assert!(history.commit(id, &mask(1, &[0]), 1));
        let stale = prepare(&mut history, &[(2, "pending", 20)]);
        history.reset();
        assert!(!history.commit(stale, &mask(1, &[0]), 1));
        assert_eq!(history.previous_cpu_ticks(1, "stable", Some(1)), None);
        assert_eq!(history.previous_cpu_ticks(2, "pending", Some(1)), None);
    }

    #[test]
    fn empty_snapshot_commit_clears_history() {
        let mut history = ProcessCpuHistory::new();
        let first = prepare(&mut history, &[(1, "gone", 10)]);
        assert!(history.commit(first, &mask(1, &[0]), 1));
        let empty = prepare(&mut history, &[]);
        assert!(history.commit(empty, &[], 0));
        assert_eq!(history.previous_cpu_ticks(1, "gone", Some(1)), None);
    }
}
