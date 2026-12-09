//! Cloud learning merge and export admission for the AI journal FFI.

use super::evidence::{eq, text};

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_cloud_merge_protection(
    local_flags: u32,
    now_kind: u8,
    local_rollbacks: i32,
    local_failures: i32,
    remote_rollbacks: i32,
    remote_failures: i32,
    rollbacks: *mut i32,
    failures: *mut i32,
) -> i32 {
    if rollbacks.is_null()
        || !rollbacks.is_aligned()
        || failures.is_null()
        || !failures.is_aligned()
    {
        return -1;
    }
    *rollbacks = 0;
    *failures = 0;
    if now_kind != 1 || local_flags & !1 != 0 {
        return 0;
    }
    let learned_rollbacks = local_rollbacks.max(remote_rollbacks.max(0));
    let learned_failures = local_failures.max(remote_failures.clamp(0, 3));
    if (local_flags & 1 != 0
        && learned_rollbacks == local_rollbacks
        && learned_failures == local_failures)
        || (local_flags & 1 == 0 && learned_rollbacks == 0 && learned_failures == 0)
    {
        return 0;
    }
    *rollbacks = learned_rollbacks;
    *failures = learned_failures;
    1
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_cloud_export_item(
    kind: *const u16,
    kind_len: i32,
    feature_samples: i32,
    managed: u8,
    sleeping: u8,
    rollbacks: i32,
    verification_samples: i32,
    action: *const u16,
    action_len: i32,
) -> i32 {
    let (Some(kind), Some(action)) = (text(kind, kind_len), text(action, action_len)) else {
        return -1;
    };
    i32::from(
        !(eq(kind, "service", true)
            && feature_samples > 0
            && managed == 0
            && sleeping == 0
            && rollbacks == 0
            && verification_samples == 0
            && eq(action, "none", false)),
    )
}
