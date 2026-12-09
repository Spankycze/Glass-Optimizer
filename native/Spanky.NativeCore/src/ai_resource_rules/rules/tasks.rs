//! Managed service/task/driver health-count aggregation and short task-name extraction.

use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::read_bounded_utf16_units;

use super::super::{flag, MAX_TEXT_UNITS};

const BACKSLASH_UNIT: u16 = 0x5C;

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct AiResourceHealthCountInput {
    pub managed: i32,
    pub sleeping: i32,
    pub blocked: i32,
    pub service_managed: i32,
    pub task_managed: i32,
    pub driver_managed: i32,
    pub optional_task_managed_count: i32,
    pub search_managed: u8,
    pub bluetooth_managed: u8,
    pub location_managed: u8,
    pub unused_pnp_managed: u8,
    pub search_maintenance_task_managed: u8,
    pub reserved: [u8; 3],
}

#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct AiResourceHealthCountOutput {
    pub managed: i32,
    pub sleeping: i32,
    pub blocked: i32,
    pub service_managed: i32,
    pub task_managed: i32,
    pub driver_managed: i32,
}

pub(crate) fn aggregate_health_counts(
    input: &AiResourceHealthCountInput,
) -> Option<AiResourceHealthCountOutput> {
    if input.managed < 0
        || input.sleeping < 0
        || input.blocked < 0
        || input.service_managed < 0
        || input.task_managed < 0
        || input.driver_managed < 0
        || input.optional_task_managed_count < 0
    {
        return None;
    }
    let search = i32::from(flag(input.search_managed)?);
    let bluetooth = i32::from(flag(input.bluetooth_managed)?);
    let location = i32::from(flag(input.location_managed)?);
    let unused_pnp = i32::from(flag(input.unused_pnp_managed)?);
    let search_maint_task = i32::from(flag(input.search_maintenance_task_managed)?);

    let extra_services = search + bluetooth + location;
    let extra_tasks = input.optional_task_managed_count.checked_add(search_maint_task)?;
    let extra_total = extra_services
        .checked_add(unused_pnp)?
        .checked_add(extra_tasks)?;

    Some(AiResourceHealthCountOutput {
        managed: input.managed.checked_add(extra_total)?,
        sleeping: input.sleeping.checked_add(extra_total)?,
        blocked: input.blocked,
        service_managed: input.service_managed.checked_add(extra_services)?,
        task_managed: input.task_managed.checked_add(extra_tasks)?,
        driver_managed: input.driver_managed.checked_add(unused_pnp)?,
    })
}

pub(crate) fn short_task_start_index(units: &[u16]) -> i32 {
    if let Some(pos) = units.iter().rposition(|&u| u == BACKSLASH_UNIT) {
        if pos + 1 < units.len() {
            return i32::try_from(pos + 1).unwrap_or(0);
        }
    }
    0
}

/// Aggregates base health counts with managed opt-out service/device/task flags.
///
/// # Safety
/// `input` must point to readable `AiResourceHealthCountInput`, and `output` to writable `AiResourceHealthCountOutput`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_resource_aggregate_health_counts(
    input: *const AiResourceHealthCountInput,
    output: *mut AiResourceHealthCountOutput,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if input.is_null() || output.is_null() {
            return -1;
        }
        match aggregate_health_counts(&*input) {
            Some(counts) => {
                *output = counts;
                1
            }
            None => -1,
        }
    }))
    .unwrap_or(-1)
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
