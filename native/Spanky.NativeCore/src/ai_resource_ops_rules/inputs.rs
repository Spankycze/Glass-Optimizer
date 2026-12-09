//! `#[repr(C)]` ABI input layouts for the driver, service and recovery exports.

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct AiDriverDispositionInput {
    pub managed: u8,
    pub sleeping: u8,
    pub installed: u8,
    pub windows_owned: u8,
    pub type_eligible: u8,
    pub attached_device: u8,
    pub should_release_hold: u8,
    pub original_is_demand: u8,
    pub can_restore_attached: u8,
    pub quiet_enough: u8,
    pub start_type_eligible: u8,
    pub reserved0: u8,
    pub start_type: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct AiServicePostControllerInput {
    pub managed: u8,
    pub sleeping: u8,
    pub performance_verified: u8,
    pub status_running: u8,
    pub wakeup_restore_owned: u8,
    pub start_mode_still_owned: u8,
    pub should_release_hold: u8,
    pub has_recent_demand: u8,
    pub quiet_enough: u8,
    pub can_stop: u8,
    pub has_running_dependents: u8,
    pub reserved0: u8,
    pub live_start: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct AiInterruptedRecoveryInput {
    pub is_unowned_pending: u8,
    pub is_pending: u8,
    pub has_mismatch: u8,
    pub original_task_enabled_true: u8,
    pub start_unknown: u8,
    pub start_still_owned: u8,
    pub is_reference_a: u8,
    pub reserved0: u8,
    pub item_kind: i32,
}
