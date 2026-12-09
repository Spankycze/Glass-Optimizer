//! Lian Li SL-Infinity HID controller bridge behind `LianLiSlInfinityService`.
//!
//! Split along its seams: HID discovery, open, feature/output transport and
//! retries in `device`, the protocol report builders and response parsing in
//! `reports`, the `#[no_mangle]` wrappers in `exports`, and the tests.
//! Every export, ABI and report byte stays unchanged.

mod device;
mod exports;
mod reports;

#[cfg(test)]
mod tests;

const PHYSICAL_FAN_CHANNELS: u8 = 4;
const RGB_CHANNELS: u8 = 8;
const MINIMUM_SAFE_PERCENT: i32 = 16;

const STATUS_OK: i32 = 1;
const STATUS_INVALID_ARGS: i32 = -1;

// Stage codes 2..=12 map 1:1 to the managed exception messages in
// LianLiSlInfinityService so callers preserve exact error semantics.
const STAGE_NOT_FOUND: i32 = 2;
const STAGE_OPEN_FAILED: i32 = 3;
const STAGE_NO_INPUT_REPORT: i32 = 4;
const STAGE_NO_OUTPUT_REPORT: i32 = 5;
const STAGE_NO_FEATURE_REPORT: i32 = 6;
const STAGE_OUTPUT_REPORT_TOO_LONG: i32 = 7;
const STAGE_OUTPUT_WRITE_FAILED: i32 = 8;
const STAGE_FEATURE_SEND_FAILED: i32 = 9;
const STAGE_INPUT_REPORT_FAILED: i32 = 10;
const STAGE_SHORT_RPM_REPORT: i32 = 11;
const STAGE_INVALID_RPM_VALUE: i32 = 12;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
struct HidError {
    stage: i32,
    detail_a: u32,
    detail_b: u32,
}

impl HidError {
    const fn new(stage: i32, detail_a: u32, detail_b: u32) -> Self {
        Self {
            stage,
            detail_a,
            detail_b,
        }
    }
}
