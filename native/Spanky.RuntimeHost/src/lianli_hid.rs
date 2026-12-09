//! Lian Li SL-Infinity HID controller bridge behind `LianLiSlInfinityService`.
//!
//! Split along its seams: controller open, report transport and retries in
//! `device`, the protocol report builders and effect mappings in `reports`, and
//! the public fan/PWM/ARGB/RPM operations in `api`. Every export, report byte
//! and error message stays unchanged.

mod api;
mod device;
mod reports;
#[cfg(test)]
mod tests;

pub use api::{
    detect, read_fan_rpms, rpm_to_percent, set_all_effect, set_all_fan_rpm, set_all_fan_speed,
    set_all_motherboard_pwm, set_argb_sync, set_channel_effect, set_fan_rpm, set_fan_speed,
    set_zone_effect,
};

pub const VENDOR_ID: u16 = 0x0CF2;
pub const PRODUCT_ID: u16 = 0xA102;
pub const PHYSICAL_FAN_CHANNELS: usize = 4;
pub const RGB_CHANNELS: usize = 8;
pub const MINIMUM_RPM: i32 = 200;
pub const MAXIMUM_RPM: i32 = 2100;
pub const MINIMUM_SAFE_RPM: i32 = 500;
pub const MINIMUM_SAFE_PERCENT: i32 = 16;
pub const MAXIMUM_READ_RPM: i32 = 6000;

#[derive(Clone, Debug, Eq, PartialEq)]
pub struct ControllerInfo {
    pub present: bool,
    pub device_path: Option<String>,
    pub display_name: String,
}
