//! Unit, limit and flag decoding shared by the AI resource-ops seams.

pub(super) const MAX_KIND_UNITS: usize = 64;
pub(super) const MAX_LOCATOR_BYTES: usize = 65_536;
pub(super) const TICKS_PER_SECOND: f64 = 10_000_000.0;

pub(super) fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}
