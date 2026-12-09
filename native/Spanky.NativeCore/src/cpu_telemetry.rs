//! CPU telemetry: the reducer, its snapshot and the C ABI around them.

mod exports;
mod reducer;
mod snapshot;
#[cfg(test)]
mod tests;

pub(crate) const KIND_TEMPERATURE: u32 = 0;
pub(crate) const KIND_LOAD: u32 = 1;
pub(crate) const KIND_CLOCK: u32 = 2;
pub(crate) const KIND_POWER: u32 = 3;
pub(crate) const FLAG_GPU: u32 = 1;
pub(crate) const FLAG_CPU: u32 = 2;
pub(crate) const FLAG_BOARD: u32 = 4;
pub(crate) const FLAG_STRICT: u32 = 8;
pub(crate) const MAX_TEXT: usize = 32_768;
pub(crate) const CPU: &[u16] = &[b'C' as u16, b'P' as u16, b'U' as u16];
pub(crate) const CPU_SENSOR_MISSING: &[u16] = &[
    b'C' as u16,
    b'P' as u16,
    b'U' as u16,
    b' ' as u16,
    b's' as u16,
    b'e' as u16,
    b'n' as u16,
    b'z' as u16,
    b'o' as u16,
    b'r' as u16,
    b' ' as u16,
    b'n' as u16,
    b'e' as u16,
    b'd' as u16,
    b'o' as u16,
    b's' as u16,
    b't' as u16,
    b'u' as u16,
    b'p' as u16,
    b'n' as u16,
    0x00fd,
];
