use super::*;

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
            unsafe { crate::write_process_snapshot(buffer, capacity, 7, Some(state), None, None) };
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
        let policy = crate::AdaptiveProcessSnapshotPolicy {
            comparable_window: comparable_window != 0,
            refresh_names: refresh_names != 0,
            foreground_pid,
        };
        let written = unsafe {
            crate::write_process_snapshot(buffer, capacity, 8, Some(state), Some(policy), None)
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
        let policy = crate::AdaptiveProcessSnapshotPolicy {
            comparable_window: comparable_window != 0,
            refresh_names: refresh_names != 0,
            foreground_pid: foreground_pid as u32,
        };
        let written = unsafe {
            crate::write_process_snapshot(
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
