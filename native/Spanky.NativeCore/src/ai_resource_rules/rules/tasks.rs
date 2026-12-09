//! Pure policy, admission, cadence, BOM, and health-aggregation rules for
//! `AiSystemResourceManagerService.cs`, `AiSystemResourceManagerService.Tick.cs`,
//! and `AiSystemResourceManagerService.Blocked.cs` (Wave 10, ABI `0x000D8E00`).

use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::read_bounded_utf16_units;

use super::super::*;

pub(crate) fn short_task_start_index(units: &[u16]) -> i32 {
    if let Some(pos) = units.iter().rposition(|&u| u == BACKSLASH_UNIT) {
        if pos + 1 < units.len() {
            return i32::try_from(pos + 1).unwrap_or(0);
        }
    }
    0
}

/// Returns the UTF-16 start index of the short task name after the final `\`.
///
/// # Safety
/// `path` must point to a NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_resource_short_task_start_index(path: *const u16) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(units) = read_bounded_utf16_units(path, MAX_TEXT_UNITS) else {
            return -1;
        };
        short_task_start_index(&units)
    }))
    .unwrap_or(-1)
}
