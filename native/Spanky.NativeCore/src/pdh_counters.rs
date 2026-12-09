use std::time::Instant;

use windows::Win32::System::Performance::{
    PdhAddEnglishCounterW, PdhCloseQuery, PdhCollectQueryData, PdhGetFormattedCounterArrayW,
    PdhGetFormattedCounterValue, PdhOpenQueryW, PDH_FMT_COUNTERVALUE, PDH_FMT_COUNTERVALUE_ITEM_W,
    PDH_FMT_DOUBLE, PDH_HCOUNTER, PDH_HQUERY,
};

const PDH_SUCCESS: u32 = 0;
const PDH_MORE_DATA: u32 = 0x8000_07D2;
/// A failed query is retried after this delay instead of on every sample tick.
const RETRY_DELAY: std::time::Duration = std::time::Duration::from_secs(300);
/// Bounds on one formatted counter array, so a broken provider cannot make this
/// sampler allocate without limit.
const MAX_ARRAY_BYTES: usize = 1024 * 1024;
const MAX_ARRAY_ITEMS: usize = 1024;
/// An instance name longer than this is treated as broken.
const NAME_UNITS_LIMIT: usize = 1024;
/// A GPU engine query hands back one row per process and engine.
const GPU_MAX_ITEMS: usize = 4096;
/// The engine counter the managed provider reads.
const GPU_ENGINE_COUNTER: &str = r"\GPU Engine(*)\Utilization Percentage";

struct CpuPdhState {
    query: PDH_HQUERY,
    counter: PDH_HCOUNTER,
    buffer: Vec<u64>,
}

#[derive(Default)]
struct CpuPdhSampler {
    state: Option<CpuPdhState>,
    retry_after: Option<std::time::Instant>,
}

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

static CPU_PDH: std::sync::OnceLock<std::sync::Mutex<CpuPdhSampler>> = std::sync::OnceLock::new();

struct DiskPdhState {
    query: PDH_HQUERY,
    busy: PDH_HCOUNTER,
    latency: PDH_HCOUNTER,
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

static DISK_PDH: std::sync::OnceLock<std::sync::Mutex<Option<DiskPdhState>>> =
    std::sync::OnceLock::new();

struct GpuPdhState {
    query: PDH_HQUERY,
    counter: PDH_HCOUNTER,
    /// Reused across samples; `u64` storage guarantees alignment for `PDH_FMT_COUNTERVALUE_ITEM_W`.
    buffer: Vec<u64>,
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

static GPU_PDH: std::sync::OnceLock<std::sync::Mutex<Option<GpuPdhState>>> =
    std::sync::OnceLock::new();

unsafe fn add_english_counter(query: PDH_HQUERY, path: &str) -> Option<PDH_HCOUNTER> {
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

unsafe fn read_disk_counter(counter: PDH_HCOUNTER) -> Option<f64> {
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
fn utf16_contains_ascii(haystack: &[u16], needle: &[u8]) -> bool {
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
fn open_gpu_query() -> Option<GpuPdhState> {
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
fn ensure_open_gpu_query(state: &mut Option<GpuPdhState>) -> Option<&mut GpuPdhState> {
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
unsafe fn peak_gpu_usage(items: &CounterItems<'_>) -> Option<f64> {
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
unsafe fn item_gpu_usage(
    item: &PDH_FMT_COUNTERVALUE_ITEM_W,
    start: usize,
    end: usize,
) -> Option<f64> {
    let value = percent_value(item.FmtValue.CStatus, item.FmtValue.Anonymous.doubleValue)?;
    let units = unsafe { row_units(item, start, end) }?;
    is_gpu_engine(units).then_some(value)
}

/// Only the 3D and Compute engine instances count, matching the managed provider.
fn is_gpu_engine(units: &[u16]) -> bool {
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

/// A validated logical-processor sample: the instance name's UTF-16 units live
/// inside the query buffer this sampler keeps, so only their address and length
/// travel with the value.
struct CpuSample {
    name: *const u16,
    length: usize,
    value: f64,
}

/// The filled buffer of one `PdhGetFormattedCounterArrayW` call, addressed the
/// way the returned items point into it.
struct CounterItems<'a> {
    items: &'a [PDH_FMT_COUNTERVALUE_ITEM_W],
    start: usize,
    end: usize,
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

/// Brings the query up and answers `None` for the call that only warmed it up.
fn ensure_open_sampler(sampler: &mut CpuPdhSampler) -> Option<&mut CpuPdhState> {
    if sampler.state.is_none() {
        if sampler
            .retry_after
            .is_some_and(|deadline| Instant::now() < deadline)
        {
            return None;
        }
        let Some(state) = open_logical_cpu_query() else {
            sampler.retry_after = Some(Instant::now() + RETRY_DELAY);
            return None;
        };
        // A rate counter needs a later observation, not a second immediate collection.
        let _ = unsafe { PdhCollectQueryData(state.query) };
        sampler.state = Some(state);
        sampler.retry_after = None;
        return None;
    }
    let state = sampler.state.as_mut()?;
    if unsafe { PdhCollectQueryData(state.query) } != PDH_SUCCESS {
        return None;
    }
    Some(state)
}

/// Opens the `Processor Information` query, closing a half-open one on failure so
/// the next attempt starts clean.
fn open_logical_cpu_query() -> Option<CpuPdhState> {
    let mut query = PDH_HQUERY::default();
    let mut counter = PDH_HCOUNTER::default();
    let opened = unsafe {
        PdhOpenQueryW(None, 0, &mut query) == PDH_SUCCESS
            && PdhAddEnglishCounterW(
                query,
                windows::core::w!("\\Processor Information(*)\\% Processor Time"),
                0,
                &mut counter,
            ) == PDH_SUCCESS
    };
    if opened {
        return Some(CpuPdhState {
            query,
            counter,
            buffer: Vec::new(),
        });
    }
    if !query.is_invalid() {
        let _ = unsafe { PdhCloseQuery(query) };
    }
    None
}

/// Asks for the counter array twice: once for its size, then into the buffer the
/// sampler reuses across calls. `max_items` bounds how many rows one query may
/// hand back.
fn collect_items(
    buffer: &mut Vec<u64>,
    counter: PDH_HCOUNTER,
    max_items: usize,
) -> Option<CounterItems<'_>> {
    let mut bytes = 0u32;
    let mut count = 0u32;
    let status = unsafe {
        PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, &mut bytes, &mut count, None)
    };
    if status != PDH_MORE_DATA || bytes == 0 || count == 0 || bytes as usize > MAX_ARRAY_BYTES {
        return None;
    }
    let words = (bytes as usize).div_ceil(std::mem::size_of::<u64>());
    if buffer.len() < words {
        buffer.try_reserve(words - buffer.len()).ok()?;
        buffer.resize(words, 0);
    }
    let mut available = (buffer.len() * std::mem::size_of::<u64>()) as u32;
    let status = unsafe {
        PdhGetFormattedCounterArrayW(
            counter,
            PDH_FMT_DOUBLE,
            &mut available,
            &mut count,
            Some(buffer.as_mut_ptr().cast::<PDH_FMT_COUNTERVALUE_ITEM_W>()),
        )
    };
    let capacity = buffer.len() * std::mem::size_of::<u64>();
    if status != PDH_SUCCESS || available as usize > capacity {
        return None;
    }
    let count = count as usize;
    let stride = std::mem::size_of::<PDH_FMT_COUNTERVALUE_ITEM_W>();
    if count > max_items || count.saturating_mul(stride) > available as usize {
        return None;
    }
    let items = unsafe {
        std::slice::from_raw_parts(buffer.as_ptr().cast::<PDH_FMT_COUNTERVALUE_ITEM_W>(), count)
    };
    let start = buffer.as_ptr() as usize;
    Some(CounterItems {
        items,
        start,
        end: start + available as usize,
    })
}

/// Highest valid sample across the instances of one counter array.
///
/// # Safety
/// `items` must describe a buffer `PdhGetFormattedCounterArrayW` filled in full.
unsafe fn peak_sample(items: &CounterItems<'_>) -> Option<CpuSample> {
    let mut best: Option<CpuSample> = None;
    for item in items.items {
        let sample = unsafe { item_sample(item, items.start, items.end) };
        let Some(sample) = sample else {
            continue;
        };
        if best
            .as_ref()
            .is_some_and(|current| sample.value <= current.value)
        {
            continue;
        }
        best = Some(sample);
    }
    best
}

/// One counter array item reduced to a sample, or `None` when PDH flagged it
/// unusable or its instance name is not one of ours.
/// # Safety
/// `item` must be one element of the buffer `start`/`end` describe.
unsafe fn item_sample(
    item: &PDH_FMT_COUNTERVALUE_ITEM_W,
    start: usize,
    end: usize,
) -> Option<CpuSample> {
    let value = percent_value(item.FmtValue.CStatus, item.FmtValue.Anonymous.doubleValue)?;
    let units = unsafe { row_units(item, start, end) }?;
    if !is_valid_logical_cpu_name(units) {
        return None;
    }
    Some(CpuSample {
        name: units.as_ptr(),
        length: units.len(),
        value,
    })
}

/// A sample counts only when PDH flagged it valid and the value is a percentage.
fn percent_value(status: u32, value: f64) -> Option<f64> {
    if status > 1 || !value.is_finite() || !(0.0..=100.0).contains(&value) {
        return None;
    }
    Some(value)
}

/// How many UTF-16 units the instance name at `address` can occupy before the
/// provider's returned byte count (`end`) runs out. `None` when the name does
/// not sit inside the buffer at all.
fn name_window(start: usize, address: usize, end: usize) -> Option<usize> {
    if address < start || address >= end {
        return None;
    }
    Some(((end - address) / 2).min(NAME_UNITS_LIMIT))
}

/// The NUL-terminated instance name of one counter row, bounded by the filled
/// buffer.
///
/// # Safety
/// `item` must be one element of the buffer `start`/`end` describe.
unsafe fn row_units(
    item: &PDH_FMT_COUNTERVALUE_ITEM_W,
    start: usize,
    end: usize,
) -> Option<&[u16]> {
    let name = item.szName.0;
    let address = name as usize;
    if name.is_null() || !name.is_aligned() {
        return None;
    }
    let window = name_window(start, address, end)?;
    // SAFETY: `name_window` proved the address sits inside the buffer the
    // provider filled and bounded the units it can cover.
    let units = unsafe { std::slice::from_raw_parts(name, window) };
    nul_terminated(units)
}

/// The units before the first NUL, or `None` when the window has none.
fn nul_terminated(window: &[u16]) -> Option<&[u16]> {
    let length = window.iter().position(|&unit| unit == 0)?;
    Some(&window[..length])
}

/// Copies the instance name out as UTF-8 and the percentage, and reports the
/// byte count the caller must provide, NUL included.
unsafe fn write_peak(
    name: *mut u8,
    capacity: usize,
    sample: &CpuSample,
    percent: *mut f64,
) -> usize {
    let required = sample.length + 1;
    if name.is_null() || capacity < required {
        return required;
    }
    let units = unsafe { std::slice::from_raw_parts(sample.name, sample.length) };
    for (index, &unit) in units.iter().enumerate() {
        *name.add(index) = unit as u8;
    }
    *name.add(sample.length) = 0;
    *percent = sample.value;
    required
}

fn is_valid_non_negative_i32_utf16(units: &[u16]) -> bool {
    if units.is_empty() {
        return false;
    }
    let mut acc: i32 = 0;
    for &unit in units {
        if !(u16::from(b'0')..=u16::from(b'9')).contains(&unit) {
            return false;
        }
        let digit = i32::from((unit - u16::from(b'0')) as u8);
        let Some(next) = acc.checked_mul(10).and_then(|v| v.checked_add(digit)) else {
            return false;
        };
        acc = next;
    }
    true
}

pub(crate) fn is_valid_logical_cpu_name(units: &[u16]) -> bool {
    if units.is_empty() {
        return false;
    }
    if let Some(comma) = units.iter().position(|&unit| unit == u16::from(b',')) {
        is_valid_non_negative_i32_utf16(&units[..comma])
            && is_valid_non_negative_i32_utf16(&units[comma + 1..])
    } else {
        is_valid_non_negative_i32_utf16(units)
    }
}

#[no_mangle]
pub extern "C" fn spanky_dispose_logical_cpu_pdh() {
    if let Some(lock) = CPU_PDH.get() {
        if let Ok(mut sampler) = lock.lock() {
            *sampler = CpuPdhSampler::default();
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn utf16_contains_ascii_matches_case_insensitively_and_rejects_non_ascii() {
        let gpu_3d: Vec<u16> = "pid_1234_luid_0x0000_engtype_3D".encode_utf16().collect();
        assert!(utf16_contains_ascii(&gpu_3d, b"engtype_3d"));
        assert!(!utf16_contains_ascii(&gpu_3d, b"engtype_compute"));

        let non_ascii: Vec<u16> = "ěngtype_3d".encode_utf16().collect();
        assert!(!utf16_contains_ascii(&non_ascii, b"engtype_3d"));
    }

    #[test]
    fn is_valid_logical_cpu_name_validates_single_and_group_formats() {
        let encode = |s: &str| -> Vec<u16> { s.encode_utf16().collect() };
        assert!(is_valid_logical_cpu_name(&encode("0,15")));
        assert!(is_valid_logical_cpu_name(&encode("7")));
        assert!(!is_valid_logical_cpu_name(&encode("_Total")));
        assert!(!is_valid_logical_cpu_name(&encode("0,_Total")));
        assert!(!is_valid_logical_cpu_name(&encode("")));
    }

    #[test]
    fn only_a_valid_percentage_counts_as_a_sample() {
        assert_eq!(percent_value(0, 42.5), Some(42.5));
        assert_eq!(percent_value(1, 0.0), Some(0.0));
        assert_eq!(percent_value(1, 100.0), Some(100.0));
        // CStatus above one is PDH's own "no data" mark.
        assert_eq!(percent_value(2, 42.5), None);
        assert_eq!(percent_value(1, f64::NAN), None);
        assert_eq!(percent_value(0, f64::INFINITY), None);
        assert_eq!(percent_value(0, -0.5), None);
        assert_eq!(percent_value(0, 100.5), None);
    }

    #[test]
    fn a_name_window_stays_inside_the_filled_buffer() {
        // The name starts four units into a buffer that ends 40 bytes later, so
        // eighteen units fit; the cap only bites on a longer remaining span.
        assert_eq!(name_window(1_000, 1_008, 1_040), Some(16));
        assert_eq!(name_window(0, 0, 4), Some(2));
        assert_eq!(
            name_window(0, 0, 2 * NAME_UNITS_LIMIT + 2),
            Some(NAME_UNITS_LIMIT)
        );
        // An odd tail cannot hold a whole unit.
        assert_eq!(name_window(0, 0, 1), Some(0));
        // A name at or past the end, or before the buffer, has no window.
        assert_eq!(name_window(1_000, 1_040, 1_040), None);
        assert_eq!(name_window(1_000, 1_041, 1_040), None);
        assert_eq!(name_window(1_000, 999, 1_040), None);
    }

    #[test]
    fn nul_terminated_stops_at_the_terminator() {
        let with_nul = [u16::from(b'a'), u16::from(b'b'), 0, u16::from(b'c')];
        assert_eq!(
            nul_terminated(&with_nul),
            Some(&[u16::from(b'a'), u16::from(b'b')][..])
        );
        assert_eq!(nul_terminated(&[0u16, 1]), Some(&[][..]));
        // Without a terminator there is no name to read.
        assert_eq!(nul_terminated(&[1u16, 2]), None);
    }

    #[test]
    fn a_row_name_is_read_from_the_buffer_it_points_into() {
        let mut names: Vec<u16> = "pid_7_engtype_3D\0".encode_utf16().collect();
        let start = names.as_ptr() as usize;
        let end = start + names.len() * 2;
        let mut item: PDH_FMT_COUNTERVALUE_ITEM_W = unsafe { std::mem::zeroed() };
        item.szName.0 = names.as_mut_ptr();

        let units = unsafe { row_units(&item, start, end) };
        assert_eq!(units, Some(&names[..names.len() - 1]));

        // A window that starts past the name has nothing to read.
        assert_eq!(unsafe { row_units(&item, start + 2, end) }, None);
        // A name at the buffer end, or a null one, is refused.
        assert_eq!(unsafe { row_units(&item, end, end) }, None);
        item.szName.0 = std::ptr::null_mut();
        assert_eq!(unsafe { row_units(&item, start, end) }, None);
        // Without a terminator inside the window there is no name.
        item.szName.0 = names.as_mut_ptr();
        assert_eq!(unsafe { row_units(&item, start, start + 4) }, None);
    }

    #[test]
    fn only_3d_and_compute_engines_count() {
        let encode = |text: &str| -> Vec<u16> { text.encode_utf16().collect() };
        assert!(is_gpu_engine(&encode(
            "pid_1_luid_0x0_0x0_phys_0_eng_0_engtype_3D"
        )));
        assert!(is_gpu_engine(&encode("pid_2_luid_0x0_0x0_engtype_Compute")));
        assert!(!is_gpu_engine(&encode("pid_3_luid_0x0_0x0_engtype_Copy")));
        assert!(!is_gpu_engine(&encode("")));
        // A non-ASCII unit cannot satisfy an ASCII needle.
        assert!(!is_gpu_engine(&encode("engtype_3\u{10e}")));
    }

    #[test]
    fn a_gpu_row_needs_a_valid_percentage_and_an_engine_name() {
        let mut names: Vec<u16> = "pid_9_engtype_3D\0".encode_utf16().collect();
        let start = names.as_ptr() as usize;
        let end = start + names.len() * 2;
        let mut item: PDH_FMT_COUNTERVALUE_ITEM_W = unsafe { std::mem::zeroed() };
        item.szName.0 = names.as_mut_ptr();
        item.FmtValue.Anonymous.doubleValue = 37.5;
        assert_eq!(unsafe { item_gpu_usage(&item, start, end) }, Some(37.5));

        // PDH's own "no data" mark turns the row into nothing.
        item.FmtValue.CStatus = 2;
        assert_eq!(unsafe { item_gpu_usage(&item, start, end) }, None);

        // A copy engine is not reported even with a valid percentage.
        let mut copy: Vec<u16> = "pid_9_engtype_Copy\0".encode_utf16().collect();
        let copy_start = copy.as_ptr() as usize;
        let copy_end = copy_start + copy.len() * 2;
        let mut copy_item: PDH_FMT_COUNTERVALUE_ITEM_W = unsafe { std::mem::zeroed() };
        copy_item.szName.0 = copy.as_mut_ptr();
        copy_item.FmtValue.Anonymous.doubleValue = 10.0;
        assert_eq!(
            unsafe { item_gpu_usage(&copy_item, copy_start, copy_end) },
            None
        );
    }
}
