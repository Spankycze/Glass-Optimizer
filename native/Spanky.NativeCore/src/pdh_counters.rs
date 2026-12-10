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

static CPU_PDH: std::sync::OnceLock<std::sync::Mutex<CpuPdhSampler>> = std::sync::OnceLock::new();

struct DiskPdhState {
    query: PDH_HQUERY,
    busy: PDH_HCOUNTER,
    latency: PDH_HCOUNTER,
}

static DISK_PDH: std::sync::OnceLock<std::sync::Mutex<Option<DiskPdhState>>> =
    std::sync::OnceLock::new();

struct GpuPdhState {
    query: PDH_HQUERY,
    counter: PDH_HCOUNTER,
    /// Reused across samples; `u64` storage guarantees alignment for `PDH_FMT_COUNTERVALUE_ITEM_W`.
    buffer: Vec<u64>,
}

static GPU_PDH: std::sync::OnceLock<std::sync::Mutex<Option<GpuPdhState>>> =
    std::sync::OnceLock::new();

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

mod part1;
mod part2;

#[allow(unused_imports)]
pub(crate) use part2::{is_valid_logical_cpu_name};
#[cfg(test)]
mod tests;
