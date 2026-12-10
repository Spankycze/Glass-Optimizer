use super::*;

/// Brings the query up and answers `None` for the call that only warmed it up.
pub(super) fn ensure_open_sampler(sampler: &mut CpuPdhSampler) -> Option<&mut CpuPdhState> {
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
pub(super) fn open_logical_cpu_query() -> Option<CpuPdhState> {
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
pub(super) fn collect_items(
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
pub(super) unsafe fn peak_sample(items: &CounterItems<'_>) -> Option<CpuSample> {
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
pub(super) unsafe fn item_sample(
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
pub(super) fn percent_value(status: u32, value: f64) -> Option<f64> {
    if status > 1 || !value.is_finite() || !(0.0..=100.0).contains(&value) {
        return None;
    }
    Some(value)
}

/// How many UTF-16 units the instance name at `address` can occupy before the
/// provider's returned byte count (`end`) runs out. `None` when the name does
/// not sit inside the buffer at all.
pub(super) fn name_window(start: usize, address: usize, end: usize) -> Option<usize> {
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
pub(super) unsafe fn row_units(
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
pub(super) fn nul_terminated(window: &[u16]) -> Option<&[u16]> {
    let length = window.iter().position(|&unit| unit == 0)?;
    Some(&window[..length])
}

/// Copies the instance name out as UTF-8 and the percentage, and reports the
/// byte count the caller must provide, NUL included.
pub(super) unsafe fn write_peak(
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

pub(super) fn is_valid_non_negative_i32_utf16(units: &[u16]) -> bool {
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
