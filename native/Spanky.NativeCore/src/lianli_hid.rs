mod device;
mod exports;
mod reports;
#[cfg(test)]
mod tests;

pub(super) const VENDOR_ID: u16 = 0x0CF2;
pub(super) const PRODUCT_ID: u16 = 0xA102;
pub(super) const PHYSICAL_FAN_CHANNELS: u8 = 4;
pub(super) const RGB_CHANNELS: u8 = 8;
pub(super) const MINIMUM_SAFE_PERCENT: i32 = 16;
pub(super) const RETRY_ATTEMPTS: usize = 3;
pub(super) const MAX_ENUM_INTERFACES: u32 = 8192;

pub(super) const GENERIC_READ: u32 = 0x8000_0000;
pub(super) const GENERIC_WRITE: u32 = 0x4000_0000;

pub(super) const STATUS_OK: i32 = 1;
pub(super) const STATUS_INVALID_ARGS: i32 = -1;

// Stage codes 2..=12 map 1:1 to the managed exception messages in
// LianLiSlInfinityService so callers preserve exact error semantics.
pub(super) const STAGE_NOT_FOUND: i32 = 2;
pub(super) const STAGE_OPEN_FAILED: i32 = 3;
pub(super) const STAGE_NO_INPUT_REPORT: i32 = 4;
pub(super) const STAGE_NO_OUTPUT_REPORT: i32 = 5;
pub(super) const STAGE_NO_FEATURE_REPORT: i32 = 6;
pub(super) const STAGE_OUTPUT_REPORT_TOO_LONG: i32 = 7;
pub(super) const STAGE_OUTPUT_WRITE_FAILED: i32 = 8;
pub(super) const STAGE_FEATURE_SEND_FAILED: i32 = 9;
pub(super) const STAGE_INPUT_REPORT_FAILED: i32 = 10;
pub(super) const STAGE_SHORT_RPM_REPORT: i32 = 11;
pub(super) const STAGE_INVALID_RPM_VALUE: i32 = 12;
