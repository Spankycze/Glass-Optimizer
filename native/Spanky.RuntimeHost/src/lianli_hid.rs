mod api;
mod device;
mod reports;

pub use api::*;

pub const VENDOR_ID: u16 = 0x0CF2;
pub const PRODUCT_ID: u16 = 0xA102;
pub const PHYSICAL_FAN_CHANNELS: usize = 4;
pub const RGB_CHANNELS: usize = 8;
pub const MINIMUM_RPM: i32 = 200;
pub const MAXIMUM_RPM: i32 = 2100;
pub const MINIMUM_SAFE_RPM: i32 = 500;
pub const MINIMUM_SAFE_PERCENT: i32 = 16;
pub const MAXIMUM_READ_RPM: i32 = 6000;

pub(super) const RETRY_ATTEMPTS: usize = 3;
pub(super) const GENERIC_READ: u32 = 0x8000_0000;
pub(super) const GENERIC_WRITE: u32 = 0x4000_0000;
