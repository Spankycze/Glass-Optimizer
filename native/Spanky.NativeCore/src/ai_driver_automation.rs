use std::panic::catch_unwind;

const SECOND_TICKS: i64 = 10_000_000;
const MINIMUM_OBSERVATION_TICKS: i64 = 30 * 60 * SECOND_TICKS;
const MAXIMUM_DISABLE_HOLD_TICKS: i64 = 24 * 60 * 60 * SECOND_TICKS;
const MAXIMUM_OBSERVATION_GAP_TICKS: i64 = 10 * 60 * SECOND_TICKS;
const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;

fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn valid_date_ticks(value: i64) -> Option<i64> {
    (0..=MAX_DATE_TICKS).contains(&value).then_some(value)
}

fn valid_date_kind(value: u8) -> bool {
    value <= 2
}

fn should_release(
    managed: u8,
    sleeping: u8,
    original_is_demand: u8,
    kind_is_driver: u8,
    has_last_changed: u8,
    last_changed_ticks: i64,
    now_ticks: i64,
) -> Option<bool> {
    let managed = flag(managed)?;
    let sleeping = flag(sleeping)?;
    let original_is_demand = flag(original_is_demand)?;
    let kind_is_driver = flag(kind_is_driver)?;
    let has_last_changed = flag(has_last_changed)?;
    let now_ticks = valid_date_ticks(now_ticks)?;
    if !managed || !sleeping || !original_is_demand || !kind_is_driver {
        return Some(false);
    }
    if !has_last_changed {
        return Some(true);
    }
    let last_changed_ticks = valid_date_ticks(last_changed_ticks)?;
    Some(
        last_changed_ticks > now_ticks
            || now_ticks as i128 - last_changed_ticks as i128 >= MAXIMUM_DISABLE_HOLD_TICKS as i128,
    )
}

fn observation_start(
    first: Option<(i64, u8)>,
    last: Option<(i64, u8)>,
    now_ticks: i64,
    now_kind: u8,
) -> Option<i64> {
    let now_ticks = valid_date_ticks(now_ticks)?;
    if !valid_date_kind(now_kind) {
        return None;
    }
    let (Some((first_ticks, first_kind)), Some((last_ticks, last_kind))) = (first, last) else {
        return Some(now_ticks);
    };
    if now_kind != 1 {
        return Some(now_ticks);
    }
    if !valid_date_kind(first_kind) || !valid_date_kind(last_kind) {
        return None;
    }
    if first_kind != 1 || last_kind != 1 {
        return Some(now_ticks);
    }
    let first_ticks = valid_date_ticks(first_ticks)?;
    let last_ticks = valid_date_ticks(last_ticks)?;
    if first_ticks > last_ticks
        || last_ticks > now_ticks
        || now_ticks as i128 - last_ticks as i128 > MAXIMUM_OBSERVATION_GAP_TICKS as i128
    {
        return Some(now_ticks);
    }
    Some(first_ticks)
}

fn live_block_code(discovered: u8, live_status: i32) -> Option<i32> {
    let discovered = flag(discovered)?;
    Some(if !discovered {
        1
    } else if live_status == 1 {
        0
    } else {
        2
    })
}

fn mutation_block_code(
    installed: u8,
    windows_owned: u8,
    service_type: i32,
    current_start: i32,
    attached_device: u8,
    fresh_quiet_evidence: u8,
) -> Option<i32> {
    let installed = flag(installed)?;
    let windows_owned = flag(windows_owned)?;
    let attached_device = flag(attached_device)?;
    let fresh_quiet_evidence = flag(fresh_quiet_evidence)?;
    Some(if !installed {
        1
    } else if !windows_owned {
        2
    } else if service_type != 1 {
        3
    } else if current_start != 3 {
        4
    } else if attached_device {
        5
    } else if !fresh_quiet_evidence {
        6
    } else {
        0
    })
}

fn can_restore_attached(
    managed: u8,
    sleeping: u8,
    original_is_demand: u8,
    kind_is_driver: u8,
    current_start: i32,
    attached: u8,
) -> Option<bool> {
    let managed = flag(managed)?;
    let sleeping = flag(sleeping)?;
    let original_is_demand = flag(original_is_demand)?;
    let kind_is_driver = flag(kind_is_driver)?;
    let attached = flag(attached)?;
    Some(
        attached
            && current_start == 4
            && managed
            && sleeping
            && original_is_demand
            && kind_is_driver,
    )
}

fn required_observation_ticks(configured_seconds: i32) -> i64 {
    (configured_seconds.clamp(0, 3600) as i64 * SECOND_TICKS).max(MINIMUM_OBSERVATION_TICKS)
}

fn ineligible_reason_code(start: i32) -> i32 {
    match start {
        0 => 1,
        1 => 2,
        2 => 3,
        4 => 4,
        _ => 5,
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_driver_should_release(
    managed: u8,
    sleeping: u8,
    original_is_demand: u8,
    kind_is_driver: u8,
    has_last_changed: u8,
    last_changed_ticks: i64,
    now_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        should_release(
            managed,
            sleeping,
            original_is_demand,
            kind_is_driver,
            has_last_changed,
            last_changed_ticks,
            now_ticks,
        )
        .map_or(-1, i32::from)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_driver_eligible_start(start: i32) -> i32 {
    catch_unwind(|| i32::from(start == 3)).unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_driver_eligible_type(service_type: i32) -> i32 {
    catch_unwind(|| i32::from(service_type == 1)).unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_driver_observation_start(
    has_first: u8,
    first_ticks: i64,
    first_kind: u8,
    has_last: u8,
    last_ticks: i64,
    last_kind: u8,
    now_ticks: i64,
    now_kind: u8,
) -> i64 {
    catch_unwind(|| {
        let Some(has_first) = flag(has_first) else {
            return -1;
        };
        let Some(has_last) = flag(has_last) else {
            return -1;
        };
        let first = has_first.then_some((first_ticks, first_kind));
        let last = has_last.then_some((last_ticks, last_kind));
        observation_start(first, last, now_ticks, now_kind).unwrap_or(-1)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_driver_live_block_code(discovered: u8, live_status: i32) -> i32 {
    catch_unwind(|| live_block_code(discovered, live_status).unwrap_or(-1)).unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_driver_mutation_block_code(
    installed: u8,
    windows_owned: u8,
    service_type: i32,
    current_start: i32,
    attached_device: u8,
    fresh_quiet_evidence: u8,
) -> i32 {
    catch_unwind(|| {
        mutation_block_code(
            installed,
            windows_owned,
            service_type,
            current_start,
            attached_device,
            fresh_quiet_evidence,
        )
        .unwrap_or(-1)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_driver_can_restore_attached(
    managed: u8,
    sleeping: u8,
    original_is_demand: u8,
    kind_is_driver: u8,
    current_start: i32,
    attached: u8,
) -> i32 {
    catch_unwind(|| {
        can_restore_attached(
            managed,
            sleeping,
            original_is_demand,
            kind_is_driver,
            current_start,
            attached,
        )
        .map_or(-1, i32::from)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_driver_required_observation_ticks(configured_seconds: i32) -> i64 {
    catch_unwind(|| required_observation_ticks(configured_seconds)).unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_driver_ineligible_reason_code(start: i32) -> i32 {
    catch_unwind(|| ineligible_reason_code(start)).unwrap_or(-1)
}
