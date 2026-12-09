//! Item-kind and driver-disposition classification.

use std::panic::{catch_unwind, AssertUnwindSafe};

use super::inputs::AiDriverDispositionInput;
use super::units::{flag, MAX_KIND_UNITS};

use crate::bounded_utf16_or_empty;

/// `AiSystemRuntimeItemState.Kind` classification codes.
pub const ITEM_KIND_UNKNOWN: i32 = 0;
pub const ITEM_KIND_SERVICE: i32 = 1;
pub const ITEM_KIND_TASK: i32 = 2;
pub const ITEM_KIND_DRIVER: i32 = 3;

/// Driver evaluation disposition codes (`spanky_ai_ops_classify_driver_disposition`).
pub const DRIVER_DISP_OBSERVE: i32 = 0;
pub const DRIVER_DISP_BLOCK_NOT_INSTALLED: i32 = 1;
pub const DRIVER_DISP_BLOCK_UNTRUSTED_OWNED: i32 = 2;
pub const DRIVER_DISP_BLOCK_UNTRUSTED_UNOWNED: i32 = 3;
pub const DRIVER_DISP_BLOCK_INELIGIBLE_TYPE: i32 = 4;
pub const DRIVER_DISP_BLOCK_UNKNOWN_START_RETAIN: i32 = 5;
pub const DRIVER_DISP_RESTORE_HOLD_EXPIRED: i32 = 6;
pub const DRIVER_DISP_BLOCK_HOLD_MISSING_ORIGINAL: i32 = 7;
pub const DRIVER_DISP_RESTORE_ATTACHED_DEVICE: i32 = 8;
pub const DRIVER_DISP_BLOCK_ATTACHED_MISSING_ORIGINAL: i32 = 9;
pub const DRIVER_DISP_RELINQUISH_EXTERNAL_RESTORE: i32 = 10;
pub const DRIVER_DISP_RESET_OBSERVATION: i32 = 11;
pub const DRIVER_DISP_BLOCK_INELIGIBLE_START: i32 = 12;
pub const DRIVER_DISP_BLOCK_ATTACHED_ACTIVE: i32 = 13;

fn classify_item_kind(kind: &str) -> i32 {
    if kind.eq_ignore_ascii_case("service") {
        ITEM_KIND_SERVICE
    } else if kind.eq_ignore_ascii_case("task") {
        ITEM_KIND_TASK
    } else if kind.eq_ignore_ascii_case("driver") {
        ITEM_KIND_DRIVER
    } else {
        ITEM_KIND_UNKNOWN
    }
}

fn classify_driver_disposition(input: &AiDriverDispositionInput) -> Option<i32> {
    let managed = flag(input.managed)?;
    let sleeping = flag(input.sleeping)?;
    let installed = flag(input.installed)?;
    let windows_owned = flag(input.windows_owned)?;
    let type_eligible = flag(input.type_eligible)?;
    let attached_device = flag(input.attached_device)?;
    let should_release_hold = flag(input.should_release_hold)?;
    let original_is_demand = flag(input.original_is_demand)?;
    let can_restore_attached = flag(input.can_restore_attached)?;
    let quiet_enough = flag(input.quiet_enough)?;
    let start_type_eligible = flag(input.start_type_eligible)?;
    let start = input.start_type;

    if !installed {
        return Some(DRIVER_DISP_BLOCK_NOT_INSTALLED);
    }
    if !windows_owned {
        return Some(if managed && sleeping {
            DRIVER_DISP_BLOCK_UNTRUSTED_OWNED
        } else {
            DRIVER_DISP_BLOCK_UNTRUSTED_UNOWNED
        });
    }
    if !type_eligible {
        return Some(DRIVER_DISP_BLOCK_INELIGIBLE_TYPE);
    }
    if managed && sleeping && start < 0 {
        return Some(DRIVER_DISP_BLOCK_UNKNOWN_START_RETAIN);
    }
    if managed && sleeping && start == 4 && !attached_device && should_release_hold {
        return Some(if original_is_demand {
            DRIVER_DISP_RESTORE_HOLD_EXPIRED
        } else {
            DRIVER_DISP_BLOCK_HOLD_MISSING_ORIGINAL
        });
    }
    if managed && sleeping && start == 4 && attached_device {
        return Some(if can_restore_attached {
            DRIVER_DISP_RESTORE_ATTACHED_DEVICE
        } else {
            DRIVER_DISP_BLOCK_ATTACHED_MISSING_ORIGINAL
        });
    }
    if managed && sleeping && start != 4 {
        return Some(DRIVER_DISP_RELINQUISH_EXTERNAL_RESTORE);
    }
    if !quiet_enough || start == 4 {
        return Some(DRIVER_DISP_RESET_OBSERVATION);
    }
    if !start_type_eligible {
        return Some(DRIVER_DISP_BLOCK_INELIGIBLE_START);
    }
    if attached_device {
        return Some(DRIVER_DISP_BLOCK_ATTACHED_ACTIVE);
    }
    Some(DRIVER_DISP_OBSERVE)
}

/// Classifies an `AiSystemRuntimeItemState.Kind` string (`service`=1, `task`=2, `driver`=3, other=0).
///
/// # Safety
/// `kind` must be null or a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_ops_classify_item_kind(kind: *const u16) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(text) = bounded_utf16_or_empty(kind, MAX_KIND_UNITS) else {
            return -1;
        };
        classify_item_kind(&text)
    }))
    .unwrap_or(-1)
}

/// Classifies the live driver disposition in `EvaluateSafeDrivers`.
/// Returns a `DRIVER_DISP_*` code (`0..=13`) or `-1` on invalid input.
///
/// # Safety
/// `input` must be non-null and valid for reading `AiDriverDispositionInput`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_ops_classify_driver_disposition(
    input: *const AiDriverDispositionInput,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if input.is_null() {
            return -1;
        }
        classify_driver_disposition(&*input).unwrap_or(-1)
    }))
    .unwrap_or(-1)
}
