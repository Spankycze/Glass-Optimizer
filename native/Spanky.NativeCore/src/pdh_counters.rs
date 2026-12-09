use windows::Win32::System::Performance::{
    PdhAddEnglishCounterW, PdhCloseQuery, PdhCollectQueryData, PdhGetFormattedCounterArrayW,
    PdhGetFormattedCounterValue, PdhOpenQueryW, PDH_FMT_COUNTERVALUE, PDH_FMT_COUNTERVALUE_ITEM_W,
    PDH_FMT_DOUBLE, PDH_HCOUNTER, PDH_HQUERY,
};

const PDH_SUCCESS: u32 = 0;
const PDH_MORE_DATA: u32 = 0x8000_07D2;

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
    if state_guard.is_none() {
        let mut query = PDH_HQUERY::default();
        if PdhOpenQueryW(None, 0, &mut query) != PDH_SUCCESS {
            return 0;
        }
        let Some(counter) = add_english_counter(query, r"\GPU Engine(*)\Utilization Percentage")
        else {
            let _ = PdhCloseQuery(query);
            return 0;
        };
        if PdhCollectQueryData(query) != PDH_SUCCESS {
            let _ = PdhCloseQuery(query);
            return 0;
        }
        *state_guard = Some(GpuPdhState {
            query,
            counter,
            buffer: Vec::new(),
        });
    }
    let Some(state) = state_guard.as_mut() else {
        return 0;
    };
    if PdhCollectQueryData(state.query) != PDH_SUCCESS {
        return 0;
    }

    let mut bytes = 0u32;
    let mut count = 0u32;
    if PdhGetFormattedCounterArrayW(state.counter, PDH_FMT_DOUBLE, &mut bytes, &mut count, None)
        != PDH_MORE_DATA
        || bytes == 0
        || count == 0
        || bytes > 1024 * 1024
    {
        return 0;
    }
    let words = (bytes as usize).div_ceil(std::mem::size_of::<u64>());
    if state.buffer.len() < words {
        if state
            .buffer
            .try_reserve(words - state.buffer.len())
            .is_err()
        {
            return 0;
        }
        state.buffer.resize(words, 0);
    }
    let mut available = (state.buffer.len() * std::mem::size_of::<u64>()) as u32;
    if PdhGetFormattedCounterArrayW(
        state.counter,
        PDH_FMT_DOUBLE,
        &mut available,
        &mut count,
        Some(
            state
                .buffer
                .as_mut_ptr()
                .cast::<PDH_FMT_COUNTERVALUE_ITEM_W>(),
        ),
    ) != PDH_SUCCESS
        || available as usize > state.buffer.len() * std::mem::size_of::<u64>()
    {
        return 0;
    }
    let stride = std::mem::size_of::<PDH_FMT_COUNTERVALUE_ITEM_W>();
    if count as usize > 4096 || (count as usize).saturating_mul(stride) > available as usize {
        return 0;
    }
    let items = std::slice::from_raw_parts(
        state.buffer.as_ptr().cast::<PDH_FMT_COUNTERVALUE_ITEM_W>(),
        count as usize,
    );
    let start = state.buffer.as_ptr() as usize;
    let end = start + available as usize;
    let mut best: Option<f64> = None;
    for item in items {
        let value = item.FmtValue.Anonymous.doubleValue;
        if item.FmtValue.CStatus > 1 || !value.is_finite() || !(0.0..=100.0).contains(&value) {
            continue;
        }
        let address = item.szName.0 as usize;
        if item.szName.0.is_null()
            || !item.szName.0.is_aligned()
            || address < start
            || address >= end
        {
            continue;
        }
        let names = std::slice::from_raw_parts(item.szName.0, ((end - address) / 2).min(1024));
        let Some(length) = names.iter().position(|&unit| unit == 0) else {
            continue;
        };
        let units = &names[..length];
        if !utf16_contains_ascii(units, b"engtype_3d")
            && !utf16_contains_ascii(units, b"engtype_compute")
        {
            continue;
        }
        best = Some(best.map_or(value, |current| current.max(value)));
    }
    let Some(value) = best else {
        return 0;
    };
    *percent = value;
    1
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
    if sampler.state.is_none() {
        if sampler
            .retry_after
            .is_some_and(|deadline| std::time::Instant::now() < deadline)
        {
            return 0;
        }
        let mut query = PDH_HQUERY::default();
        let mut counter = PDH_HCOUNTER::default();
        if PdhOpenQueryW(None, 0, &mut query) != PDH_SUCCESS
            || PdhAddEnglishCounterW(
                query,
                windows::core::w!("\\Processor Information(*)\\% Processor Time"),
                0,
                &mut counter,
            ) != PDH_SUCCESS
        {
            if !query.is_invalid() {
                let _ = PdhCloseQuery(query);
            }
            sampler.retry_after =
                Some(std::time::Instant::now() + std::time::Duration::from_secs(300));
            return 0;
        }
        let _ = PdhCollectQueryData(query);
        sampler.state = Some(CpuPdhState {
            query,
            counter,
            buffer: Vec::new(),
        });
        sampler.retry_after = None;
        // A rate counter needs a later observation, not a second immediate collection.
        return 0;
    }
    let Some(state) = sampler.state.as_mut() else {
        return 0;
    };
    if PdhCollectQueryData(state.query) != PDH_SUCCESS {
        return 0;
    }

    let mut bytes = 0u32;
    let mut count = 0u32;
    let status =
        PdhGetFormattedCounterArrayW(state.counter, PDH_FMT_DOUBLE, &mut bytes, &mut count, None);
    if status != PDH_MORE_DATA || bytes == 0 || count == 0 || bytes > 1024 * 1024 {
        return 0;
    }
    let words = (bytes as usize).div_ceil(std::mem::size_of::<u64>());
    if state.buffer.len() < words {
        if state
            .buffer
            .try_reserve(words - state.buffer.len())
            .is_err()
        {
            return 0;
        }
        state.buffer.resize(words, 0);
    }
    let mut available = (state.buffer.len() * std::mem::size_of::<u64>()) as u32;
    let status = PdhGetFormattedCounterArrayW(
        state.counter,
        PDH_FMT_DOUBLE,
        &mut available,
        &mut count,
        Some(
            state
                .buffer
                .as_mut_ptr()
                .cast::<PDH_FMT_COUNTERVALUE_ITEM_W>(),
        ),
    );
    if status != PDH_SUCCESS || available as usize > state.buffer.len() * std::mem::size_of::<u64>()
    {
        return 0;
    }
    let stride = std::mem::size_of::<PDH_FMT_COUNTERVALUE_ITEM_W>();
    if count as usize > 1024 || (count as usize).saturating_mul(stride) > available as usize {
        return 0;
    }
    let items = std::slice::from_raw_parts(
        state.buffer.as_ptr().cast::<PDH_FMT_COUNTERVALUE_ITEM_W>(),
        count as usize,
    );
    let start = state.buffer.as_ptr() as usize;
    let end = start + available as usize;
    let mut best: Option<(&[u16], f64)> = None;
    for item in items {
        let value = item.FmtValue.Anonymous.doubleValue;
        if item.FmtValue.CStatus > 1 || !value.is_finite() || !(0.0..=100.0).contains(&value) {
            continue;
        }
        if best.is_some_and(|(_, current)| value <= current) {
            continue;
        }
        let address = item.szName.0 as usize;
        if item.szName.0.is_null()
            || !item.szName.0.is_aligned()
            || address < start
            || address >= end
        {
            continue;
        }
        let names = std::slice::from_raw_parts(item.szName.0, ((end - address) / 2).min(1024));
        let Some(length) = names.iter().position(|&unit| unit == 0) else {
            continue;
        };
        let units = &names[..length];
        if !is_valid_logical_cpu_name(units) {
            continue;
        }
        if best.is_none_or(|(_, current)| value > current) {
            best = Some((units, value));
        }
    }
    let Some((units, value)) = best else {
        return 0;
    };
    let required = units.len() + 1;
    if name.is_null() || capacity < required {
        return required;
    }
    for (index, &unit) in units.iter().enumerate() {
        *name.add(index) = unit as u8;
    }
    *name.add(units.len()) = 0;
    *percent = value;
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
}
