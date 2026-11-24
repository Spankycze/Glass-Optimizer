use std::panic::catch_unwind;

const NEEDS_NEW_ENDPOINT_SNAPSHOT: u32 = 0;
const SELECT_APPLY: u32 = 1;
const SELECT_APPLY_FOR_NEW_CAPTURE: u32 = 2;
const SELECT_RESTORE: u32 = 3;

fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn select_apply(
    originally_existed: bool,
    original_value: i32,
    currently_existed: bool,
    current_value: i32,
) -> i32 {
    if currently_existed && current_value == 1 {
        return 1;
    }
    if originally_existed == currently_existed
        && (!originally_existed || current_value == original_value)
    {
        return 0;
    }
    2
}

fn audio_owned_decision(operation: u32, a: u8, b: i32, c: u8, d: i32, e: u8) -> Option<i32> {
    match operation {
        NEEDS_NEW_ENDPOINT_SNAPSHOT => {
            if b != 0 || e != 0 {
                return None;
            }
            let is_already_recorded = flag(a)?;
            let property_exists = flag(c)?;
            Some(i32::from(
                !is_already_recorded && (!property_exists || d != 1),
            ))
        }
        SELECT_APPLY | SELECT_APPLY_FOR_NEW_CAPTURE => {
            if e != 0 {
                return None;
            }
            let originally_existed = flag(a)?;
            let currently_existed = flag(c)?;
            if operation == SELECT_APPLY_FOR_NEW_CAPTURE
                && currently_existed
                && d == 1
                && (!originally_existed || b != 1)
            {
                return Some(2);
            }
            Some(select_apply(originally_existed, b, currently_existed, d))
        }
        SELECT_RESTORE => {
            if b != 0 || c != 0 {
                return None;
            }
            let currently_existed = flag(a)?;
            let is_dword = flag(e)?;
            Some(i32::from(!(currently_existed && is_dword && d == 1)))
        }
        _ => None,
    }
}

#[no_mangle]
pub extern "C" fn spanky_audio_owned_decision(
    operation: u32,
    a: u8,
    b: i32,
    c: u8,
    d: i32,
    e: u8,
) -> i32 {
    catch_unwind(|| audio_owned_decision(operation, a, b, c, d, e))
        .ok()
        .flatten()
        .unwrap_or(-1)
}
