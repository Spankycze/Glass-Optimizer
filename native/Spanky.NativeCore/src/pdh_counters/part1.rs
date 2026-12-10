use super::*;
use super::part2::*;

// SAFETY: all access to these handles is serialized by CPU_PDH's mutex.
unsafe impl Send for CpuPdhState {}

impl Drop for CpuPdhState {
    fn drop(&mut self) {
        if !self.query.is_invalid() {
            unsafe {
                let _ = PdhCloseQuery(self.query);
            }
        }
    }
}

unsafe impl Send for DiskPdhState {}

impl Drop for DiskPdhState {
    fn drop(&mut self) {
        if !self.query.is_invalid() {
            unsafe {
                let _ = PdhCloseQuery(self.query);
            }
        }
    }
}

unsafe impl Send for GpuPdhState {}

impl Drop for GpuPdhState {
    fn drop(&mut self) {
        if !self.query.is_invalid() {
            unsafe {
                let _ = PdhCloseQuery(self.query);
            }
        }
    }
}

pub(super) unsafe fn add_english_counter(query: PDH_HQUERY, path: &str) -> Option<PDH_HCOUNTER> {
    let encoded: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();
    let mut counter = PDH_HCOUNTER::default();
    if PdhAddEnglishCounterW(
        query,
        windows::core::PCWSTR(encoded.as_ptr()),
        0,
        &mut counter,
    ) == PDH_SUCCESS
    {
        Some(counter)
    } else {
        None
    }
}

pub(super) unsafe fn read_disk_counter(counter: PDH_HCOUNTER) -> Option<f64> {
    if counter.is_invalid() {
        return None;
    }
    let mut value = PDH_FMT_COUNTERVALUE::default();
    if PdhGetFormattedCounterValue(counter, PDH_FMT_DOUBLE, None, &mut value) != PDH_SUCCESS
        || value.CStatus > 1
    {
        return None;
    }
    let number = value.Anonymous.doubleValue;
    number.is_finite().then_some(number)
}

/// Reads disk busy time and optional average transfer latency from one persistent PDH query.
/// Returns 1 when busy time is valid, with latency in seconds or -1 when unavailable.
/// Returns 0 when the provider cannot produce a busy sample.
///
/// # Safety
/// `busy` and `latency_seconds` must point to writable, aligned `f64` storage.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_disk_pdh(
    busy: *mut f64,
    latency_seconds: *mut f64,
) -> i32 {
    if busy.is_null() || latency_seconds.is_null() {
        return 0;
    }
    let lock = DISK_PDH.get_or_init(|| std::sync::Mutex::new(None));
    let Ok(mut state_guard) = lock.lock() else {
        return 0;
    };
    if state_guard.is_none() {
        let mut query = PDH_HQUERY::default();
        if PdhOpenQueryW(None, 0, &mut query) != PDH_SUCCESS {
            return 0;
        }
        let Some(busy_counter) = add_english_counter(query, r"\PhysicalDisk(_Total)\% Disk Time")
        else {
            let _ = PdhCloseQuery(query);
            return 0;
        };
        let latency_counter =
            add_english_counter(query, r"\PhysicalDisk(_Total)\Avg. Disk sec/Transfer")
                .unwrap_or_default();
        if PdhCollectQueryData(query) != PDH_SUCCESS {
            let _ = PdhCloseQuery(query);
            return 0;
        }
        *state_guard = Some(DiskPdhState {
            query,
            busy: busy_counter,
            latency: latency_counter,
        });
    }
    let Some(state) = state_guard.as_ref() else {
        return 0;
    };
    if PdhCollectQueryData(state.query) != PDH_SUCCESS {
        return 0;
    }
    let Some(value) = read_disk_counter(state.busy) else {
        return 0;
    };
    *busy = value;
    *latency_seconds = read_disk_counter(state.latency).unwrap_or(-1.0);
    1
}

#[no_mangle]
pub extern "C" fn spanky_dispose_disk_pdh() {
    if let Some(lock) = DISK_PDH.get() {
        if let Ok(mut state) = lock.lock() {
            *state = None;
        }
    }
}

/// Case-insensitive ASCII substring search over a UTF-16 slice.
///
/// The GPU engine filter runs once per PDH row on every sample, and the row
/// names are ASCII; folding into a `String` per row allocated three buffers
/// where a comparison needs none. A non-ASCII unit maps to a byte no needle
/// can contain, so it can never produce a false match.
pub(super) fn utf16_contains_ascii(haystack: &[u16], needle: &[u8]) -> bool {
    if needle.is_empty() || haystack.len() < needle.len() {
        return false;
    }
    haystack.windows(needle.len()).any(|window| {
        window
            .iter()
            .zip(needle)
            .all(|(unit, byte)| u8::try_from(*unit).unwrap_or(0xff).to_ascii_lowercase() == *byte)
    })
}

/// Reads the highest valid GPU engine utilization from one persistent PDH query.
/// Only 3D and Compute engines are included, matching the managed provider.
/// Returns 1 when a sample is available and 0 otherwise.
///
/// # Safety
/// `percent` must point to writable, aligned `f64` storage.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_gpu_pdh(percent: *mut f64) -> i32 {
    if percent.is_null() || !percent.is_aligned() {
        return 0;
    }
    let lock = GPU_PDH.get_or_init(|| std::sync::Mutex::new(None));
    let Ok(mut state_guard) = lock.lock() else {
        return 0;
    };
    let Some(state) = ensure_open_gpu_query(&mut state_guard) else {
        return 0;
    };
    let Some(items) = collect_items(&mut state.buffer, state.counter, GPU_MAX_ITEMS) else {
        return 0;
    };
    // SAFETY: `items` points into the buffer `collect_items` just filled.
    let value = unsafe { peak_gpu_usage(&items) };
    let Some(value) = value else {
        return 0;
    };
    *percent = value;
    1
}

/// Opens the `GPU Engine` query, closing a half-open one on failure so the next
/// attempt starts clean.
pub(super) fn open_gpu_query() -> Option<GpuPdhState> {
    let mut query = PDH_HQUERY::default();
    if unsafe { PdhOpenQueryW(None, 0, &mut query) } != PDH_SUCCESS {
        return None;
    }
    let counter = unsafe { add_english_counter(query, GPU_ENGINE_COUNTER) };
    let Some(counter) = counter else {
        let _ = unsafe { PdhCloseQuery(query) };
        return None;
    };
    if unsafe { PdhCollectQueryData(query) } != PDH_SUCCESS {
        let _ = unsafe { PdhCloseQuery(query) };
        return None;
    }
    Some(GpuPdhState {
        query,
        counter,
        buffer: Vec::new(),
    })
}

/// Opens the query on the first call and collects on every call, so the sample
/// that follows the warm-up collection is the one that gets reported.
pub(super) fn ensure_open_gpu_query(state: &mut Option<GpuPdhState>) -> Option<&mut GpuPdhState> {
    if state.is_none() {
        *state = Some(open_gpu_query()?);
    }
    let state = state.as_mut()?;
    if unsafe { PdhCollectQueryData(state.query) } != PDH_SUCCESS {
        return None;
    }
    Some(state)
}

/// Highest valid utilization across the 3D and Compute engine rows.
///
/// # Safety
/// `items` must describe a buffer `PdhGetFormattedCounterArrayW` filled in full.
pub(super) unsafe fn peak_gpu_usage(items: &CounterItems<'_>) -> Option<f64> {
    let mut best: Option<f64> = None;
    for item in items.items {
        let value = unsafe { item_gpu_usage(item, items.start, items.end) };
        let Some(value) = value else {
            continue;
        };
        if best.is_some_and(|current| value <= current) {
            continue;
        }
        best = Some(value);
    }
    best
}

/// One counter row reduced to a utilization, or `None` when PDH flagged it
/// unusable or the instance is not an engine this sampler reports.
///
/// # Safety
/// `item` must be one element of the buffer `start`/`end` describe.
pub(super) unsafe fn item_gpu_usage(
    item: &PDH_FMT_COUNTERVALUE_ITEM_W,
    start: usize,
    end: usize,
) -> Option<f64> {
    let value = percent_value(item.FmtValue.CStatus, item.FmtValue.Anonymous.doubleValue)?;
    let units = unsafe { row_units(item, start, end) }?;
    is_gpu_engine(units).then_some(value)
}

/// Only the 3D and Compute engine instances count, matching the managed provider.
pub(super) fn is_gpu_engine(units: &[u16]) -> bool {
    utf16_contains_ascii(units, b"engtype_3d") || utf16_contains_ascii(units, b"engtype_compute")
}

#[no_mangle]
pub extern "C" fn spanky_dispose_gpu_pdh() {
    if let Some(lock) = GPU_PDH.get() {
        if let Ok(mut state) = lock.lock() {
            *state = None;
        }
    }
}

/// Reads the highest valid logical-processor utilization from one read-only PDH query.
/// The return value is the required UTF-8 byte count including the trailing NUL when the
/// output buffer is null or too small; zero means that no valid sample was available.
///
/// # Safety
/// `name` may be null for a size query. When non-null, it must point to `capacity` writable
/// bytes. `percent` must point to writable f64 storage.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_logical_cpu_peak(
    name: *mut u8,
    capacity: usize,
    percent: *mut f64,
) -> usize {
    if percent.is_null() || !percent.is_aligned() {
        return 0;
    }
    let lock = CPU_PDH.get_or_init(|| std::sync::Mutex::new(CpuPdhSampler::default()));
    let Ok(mut sampler) = lock.lock() else {
        return 0;
    };
    let Some(state) = ensure_open_sampler(&mut sampler) else {
        return 0;
    };
    let Some(items) = collect_items(&mut state.buffer, state.counter, MAX_ARRAY_ITEMS) else {
        return 0;
    };
    // SAFETY: `items` points into the buffer `collect_items` just filled.
    let sample = unsafe { peak_sample(&items) };
    let Some(sample) = sample else {
        return 0;
    };
    write_peak(name, capacity, &sample, percent)
}
