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
        NEEDS_NEW_ENDPOINT_SNAPSHOT => needs_new_endpoint_snapshot(a, b, c, d, e),
        SELECT_APPLY | SELECT_APPLY_FOR_NEW_CAPTURE => {
            select_owned_decision(operation, a, b, c, d, e)
        }
        SELECT_RESTORE => restore_owned_decision(a, b, c, d, e),
        _ => None,
    }
}

/// `1` when a new endpoint snapshot is due, `0` when the current one is still valid.
fn needs_new_endpoint_snapshot(a: u8, b: i32, c: u8, d: i32, e: u8) -> Option<i32> {
    if b != 0 || e != 0 {
        return None;
    }
    let is_already_recorded = flag(a)?;
    let property_exists = flag(c)?;
    Some(i32::from(
        !is_already_recorded && (!property_exists || d != 1),
    ))
}

/// Apply, or apply-for-new-capture, on the existing `select_apply` answer.
fn select_owned_decision(operation: u32, a: u8, b: i32, c: u8, d: i32, e: u8) -> Option<i32> {
    if e != 0 {
        return None;
    }
    let originally_existed = flag(a)?;
    let currently_existed = flag(c)?;
    let capture_needs_reapply = operation == SELECT_APPLY_FOR_NEW_CAPTURE
        && currently_existed
        && d == 1
        && (!originally_existed || b != 1);
    if capture_needs_reapply {
        return Some(2);
    }
    Some(select_apply(originally_existed, b, currently_existed, d))
}

/// `1` while the restored value still stands, so nothing else must happen.
fn restore_owned_decision(a: u8, b: i32, c: u8, d: i32, e: u8) -> Option<i32> {
    if b != 0 || c != 0 {
        return None;
    }
    let currently_existed = flag(a)?;
    let is_dword = flag(e)?;
    Some(i32::from(!(currently_existed && is_dword && d == 1)))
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

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_new_snapshot_is_due_only_when_a_property_appeared_or_the_value_moved() {
        // 0 = not yet recorded, 1 = property exists, 1 = value already right.
        assert_eq!(needs_new_endpoint_snapshot(0, 0, 1, 1, 0), Some(0));
        // Property exists but carries another value.
        assert_eq!(needs_new_endpoint_snapshot(0, 0, 1, 2, 0), Some(1));
        // Property missing.
        assert_eq!(needs_new_endpoint_snapshot(0, 0, 0, 1, 0), Some(1));
        // Already recorded.
        assert_eq!(needs_new_endpoint_snapshot(1, 0, 1, 2, 0), Some(0));
        // Reserved arguments are not zero, or a flag is not a boolean.
        assert_eq!(needs_new_endpoint_snapshot(0, 1, 1, 1, 0), None);
        assert_eq!(needs_new_endpoint_snapshot(0, 0, 1, 1, 1), None);
        assert_eq!(needs_new_endpoint_snapshot(2, 0, 1, 1, 0), None);
    }

    #[test]
    fn apply_and_restore_paths_keep_their_three_answers() {
        // Apply: value already 1, unchanged, or a real change.
        assert_eq!(select_owned_decision(SELECT_APPLY, 1, 0, 1, 1, 0), Some(1));
        assert_eq!(select_owned_decision(SELECT_APPLY, 1, 5, 1, 5, 0), Some(0));
        assert_eq!(select_owned_decision(SELECT_APPLY, 0, 0, 0, 0, 0), Some(0));
        assert_eq!(select_owned_decision(SELECT_APPLY, 1, 5, 1, 6, 0), Some(2));
        // Apply for a new capture asks for 2 when it must be reapplied.
        assert_eq!(
            select_owned_decision(SELECT_APPLY_FOR_NEW_CAPTURE, 0, 1, 1, 1, 0),
            Some(2)
        );
        assert_eq!(
            select_owned_decision(SELECT_APPLY_FOR_NEW_CAPTURE, 1, 1, 1, 1, 0),
            Some(1)
        );
        // Restore: 1 while the value still stands.
        assert_eq!(restore_owned_decision(1, 0, 0, 1, 1), Some(0));
        assert_eq!(restore_owned_decision(1, 0, 0, 2, 1), Some(1));
        assert_eq!(restore_owned_decision(0, 0, 0, 1, 1), Some(1));
        assert_eq!(restore_owned_decision(1, 1, 0, 1, 1), None);
        assert_eq!(restore_owned_decision(1, 0, 1, 1, 1), None);
        assert_eq!(restore_owned_decision(1, 0, 0, 1, 2), None);
    }

    #[test]
    fn unknown_operations_and_bad_flags_answer_none() {
        assert_eq!(audio_owned_decision(9, 0, 0, 0, 0, 0), None);
        assert_eq!(spanky_audio_owned_decision(9, 0, 0, 0, 0, 0), -1);
        assert_eq!(
            audio_owned_decision(NEEDS_NEW_ENDPOINT_SNAPSHOT, 2, 0, 1, 1, 0),
            None
        );
    }
}
