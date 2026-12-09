//! `#[no_mangle]` C ABI wrappers for the SL-Infinity controller.

use std::panic::{catch_unwind, AssertUnwindSafe};
use std::thread::sleep;
use std::time::Duration;

use super::device::{
    read_fan_rpms_on_handle, send_feature_report, with_controller_retry, write_fan_speed,
    write_rgb_effect, RgbEffectParams,
};
use super::reports::{
    build_argb_sync_report, build_fan_mode_report, build_global_rgb_commit_report, map_brightness,
};
use super::{
    HidError, MINIMUM_SAFE_PERCENT, PHYSICAL_FAN_CHANNELS, RGB_CHANNELS, STATUS_INVALID_ARGS,
    STATUS_OK,
};

unsafe fn write_result(
    result: Result<(), HidError>,
    out_detail_a: *mut u32,
    out_detail_b: *mut u32,
) -> i32 {
    match result {
        Ok(()) => STATUS_OK,
        Err(error) => {
            *out_detail_a = error.detail_a;
            *out_detail_b = error.detail_b;
            error.stage
        }
    }
}

/// Sets all four physical SL-Infinity fan channels to `percent` (clamped to
/// `16..=100`), handling discovery, open, HID feature reports and retries.
///
/// # Safety
/// `out_detail_a` and `out_detail_b` must point to writable `u32` locations.
#[no_mangle]
pub unsafe extern "C" fn spanky_lianli_set_all_fan_speed(
    percent: i32,
    out_detail_a: *mut u32,
    out_detail_b: *mut u32,
) -> i32 {
    if out_detail_a.is_null() || out_detail_b.is_null() {
        return STATUS_INVALID_ARGS;
    }
    *out_detail_a = 0;
    *out_detail_b = 0;
    catch_unwind(AssertUnwindSafe(|| {
        let clamped = percent.clamp(MINIMUM_SAFE_PERCENT, 100);
        let result = with_controller_retry(|handle| {
            for channel in 0..PHYSICAL_FAN_CHANNELS {
                write_fan_speed(handle, channel, clamped)?;
            }
            Ok(())
        });
        write_result(result, out_detail_a, out_detail_b)
    }))
    .unwrap_or(STATUS_INVALID_ARGS)
}

/// Sets one SL-Infinity physical fan channel (`0..=3`) to `percent` (clamped to
/// `16..=100`), handling discovery, open, HID feature reports and retries.
///
/// # Safety
/// `out_detail_a` and `out_detail_b` must point to writable `u32` locations.
#[no_mangle]
pub unsafe extern "C" fn spanky_lianli_set_fan_speed(
    channel: i32,
    percent: i32,
    out_detail_a: *mut u32,
    out_detail_b: *mut u32,
) -> i32 {
    if out_detail_a.is_null()
        || out_detail_b.is_null()
        || !(0..i32::from(PHYSICAL_FAN_CHANNELS)).contains(&channel)
    {
        return STATUS_INVALID_ARGS;
    }
    *out_detail_a = 0;
    *out_detail_b = 0;
    catch_unwind(AssertUnwindSafe(|| {
        let ch = channel as u8;
        let clamped = percent.clamp(MINIMUM_SAFE_PERCENT, 100);
        let result = with_controller_retry(|handle| write_fan_speed(handle, ch, clamped));
        write_result(result, out_detail_a, out_detail_b)
    }))
    .unwrap_or(STATUS_INVALID_ARGS)
}

/// Switches all four physical SL-Infinity fan channels to motherboard PWM mode.
///
/// # Safety
/// `out_detail_a` and `out_detail_b` must point to writable `u32` locations.
#[no_mangle]
pub unsafe extern "C" fn spanky_lianli_set_all_motherboard_pwm(
    out_detail_a: *mut u32,
    out_detail_b: *mut u32,
) -> i32 {
    if out_detail_a.is_null() || out_detail_b.is_null() {
        return STATUS_INVALID_ARGS;
    }
    *out_detail_a = 0;
    *out_detail_b = 0;
    catch_unwind(AssertUnwindSafe(|| {
        let result = with_controller_retry(|handle| {
            for channel in 0..PHYSICAL_FAN_CHANNELS {
                send_feature_report(handle, &build_fan_mode_report(channel, true))?;
                sleep(Duration::from_millis(120));
            }
            Ok(())
        });
        write_result(result, out_detail_a, out_detail_b)
    }))
    .unwrap_or(STATUS_INVALID_ARGS)
}

/// Enables or disables motherboard ARGB sync (`enabled != 0`) on the SL-Infinity hub.
///
/// # Safety
/// `out_detail_a` and `out_detail_b` must point to writable `u32` locations.
#[no_mangle]
pub unsafe extern "C" fn spanky_lianli_set_argb_sync(
    enabled: u8,
    out_detail_a: *mut u32,
    out_detail_b: *mut u32,
) -> i32 {
    if out_detail_a.is_null() || out_detail_b.is_null() {
        return STATUS_INVALID_ARGS;
    }
    *out_detail_a = 0;
    *out_detail_b = 0;
    catch_unwind(AssertUnwindSafe(|| {
        let report = build_argb_sync_report(enabled != 0);
        let result = with_controller_retry(|handle| send_feature_report(handle, &report));
        write_result(result, out_detail_a, out_detail_b)
    }))
    .unwrap_or(STATUS_INVALID_ARGS)
}

/// Applies an RGB lighting effect across all eight SL-Infinity RGB channels and
/// sends the global RGB commit report.
///
/// # Safety
/// `out_detail_a` and `out_detail_b` must point to writable `u32` locations.
#[no_mangle]
pub unsafe extern "C" fn spanky_lianli_set_all_effect(
    mode: u8,
    speed: u8,
    direction: u8,
    red: u8,
    green: u8,
    blue: u8,
    brightness_percent: i32,
    out_detail_a: *mut u32,
    out_detail_b: *mut u32,
) -> i32 {
    if out_detail_a.is_null() || out_detail_b.is_null() {
        return STATUS_INVALID_ARGS;
    }
    *out_detail_a = 0;
    *out_detail_b = 0;
    catch_unwind(AssertUnwindSafe(|| {
        let params = RgbEffectParams {
            mode,
            speed,
            direction,
            red,
            green,
            blue,
            brightness: map_brightness(brightness_percent),
        };
        let global_commit = build_global_rgb_commit_report();
        let result = with_controller_retry(|handle| {
            for channel in 0..RGB_CHANNELS {
                write_rgb_effect(handle, channel, params)?;
            }
            send_feature_report(handle, &global_commit)?;
            sleep(Duration::from_millis(20));
            Ok(())
        });
        write_result(result, out_detail_a, out_detail_b)
    }))
    .unwrap_or(STATUS_INVALID_ARGS)
}

/// Reads all four SL-Infinity tachometer channels including controller discovery,
/// open and retry logic so callers need no Win32 handle P/Invoke at all.
///
/// # Safety
/// `out_rpms` must point to four writable `i32` slots; `out_detail_a` and
/// `out_detail_b` must point to writable `u32` locations.
#[no_mangle]
pub unsafe extern "C" fn spanky_lianli_read_fan_rpms_retry(
    out_rpms: *mut i32,
    out_detail_a: *mut u32,
    out_detail_b: *mut u32,
) -> i32 {
    if out_rpms.is_null() || out_detail_a.is_null() || out_detail_b.is_null() {
        return STATUS_INVALID_ARGS;
    }
    *out_detail_a = 0;
    *out_detail_b = 0;
    catch_unwind(AssertUnwindSafe(|| {
        match with_controller_retry(|handle| read_fan_rpms_on_handle(handle)) {
            Ok(rpms) => {
                for (index, value) in rpms.iter().enumerate() {
                    *out_rpms.add(index) = *value;
                }
                STATUS_OK
            }
            Err(error) => {
                *out_detail_a = error.detail_a;
                *out_detail_b = error.detail_b;
                error.stage
            }
        }
    }))
    .unwrap_or(STATUS_INVALID_ARGS)
}
