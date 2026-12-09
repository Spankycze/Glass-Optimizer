use std::io;

use super::exports::SmoothnessExports;
use super::health::LogicalCorePeak;
use super::policy::invalid_evidence;

const LOGICAL_PROCESSOR_BUFFER_BYTES: usize = 64;

pub(super) fn read_physical_memory(exports: SmoothnessExports) -> io::Result<(u64, u64)> {
    let mut total = 0_u64;
    let mut available = 0_u64;
    // SAFETY: Oba výstupní ukazatele směřují na platné místní u64 proměnné.
    let result = unsafe { (exports.read_physical_memory)(&mut total, &mut available) };
    if result != 1 || total == 0 || available > total {
        return Err(invalid_evidence("physical memory"));
    }
    Ok((total, available))
}
pub(super) fn read_logical_cpu_peak(exports: SmoothnessExports) -> Option<LogicalCorePeak> {
    let mut name = [0_u8; LOGICAL_PROCESSOR_BUFFER_BYTES];
    let mut percent = 0.0_f64;
    // SAFETY: Buffer je zapisovatelný po celou deklarovanou kapacitu a percent
    // je platný výstupní f64 slot; export respektuje capacity.
    let required =
        unsafe { (exports.read_logical_cpu_peak)(name.as_mut_ptr(), name.len(), &mut percent) };
    if !(2..=LOGICAL_PROCESSOR_BUFFER_BYTES).contains(&required)
        || name[required - 1] != 0
        || !percent.is_finite()
        || !(0.0..=100.0).contains(&percent)
    {
        return None;
    }
    let text = std::str::from_utf8(&name[..required - 1]).ok()?;
    (!text.is_empty()).then(|| LogicalCorePeak {
        percent,
        name: text.to_string(),
    })
}
pub(super) fn read_disk_pdh(exports: SmoothnessExports) -> (Option<f64>, Option<f64>) {
    let mut busy = 0.0_f64;
    let mut latency_seconds = -1.0_f64;
    // SAFETY: Oba výstupní ukazatele směřují na platné místní f64 proměnné.
    let result = unsafe { (exports.read_disk_pdh)(&mut busy, &mut latency_seconds) };
    if result != 1 || !busy.is_finite() {
        return (None, None);
    }
    let busy = busy.clamp(0.0, 100.0);
    let latency_ms = if latency_seconds.is_finite() && (0.0..=5.0).contains(&latency_seconds) {
        Some(latency_seconds * 1000.0)
    } else {
        None
    };
    (Some(busy), latency_ms)
}
