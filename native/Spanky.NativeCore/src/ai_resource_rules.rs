//! Pure policy, admission, cadence, BOM, and health-aggregation rules for
//! `AiSystemResourceManagerService.cs`, `AiSystemResourceManagerService.Tick.cs`,
//! and `AiSystemResourceManagerService.Blocked.cs` (Wave 10, ABI `0x000D8E00`).

const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;
const MAX_TEXT_UNITS: usize = 32_767;
const BACKSLASH_UNIT: u16 = 0x5C;

/// `spanky_ai_resource_classify_bom` return codes.
pub const BOM_UTF8_NONE: i32 = 0;
pub const BOM_UTF8: i32 = 1;
pub const BOM_UTF16_LE: i32 = 2;
pub const BOM_UTF16_BE: i32 = 3;
pub const BOM_UTF32_LE: i32 = 4;
pub const BOM_UTF32_BE: i32 = 5;

/// `spanky_ai_resource_classify_action_kind` scope codes.
pub const ACTION_SCOPE_SEARCH: i32 = 0;
pub const ACTION_SCOPE_SERVICE_OPT_OUT: i32 = 1;
pub const ACTION_SCOPE_PNP_DEVICE: i32 = 2;
pub const ACTION_SCOPE_MAINTENANCE_TASK: i32 = 3;
pub const ACTION_SCOPE_OPTIONAL_TASK: i32 = 4;

/// `spanky_ai_resource_classify_action_kind` result codes.
pub const ACTION_KIND_AUTOMATIC_OPT_OUT: i32 = 0;
pub const ACTION_KIND_AI_RESTORE: i32 = 1;
pub const ACTION_KIND_EXTERNAL_OVERRIDE: i32 = 2;
pub const ACTION_KIND_OWNERSHIP_RECOVERED: i32 = 3;

/// `spanky_ai_resource_evaluate_tick_gates` result bitflags.
pub const TICK_GATE_INVENTORY_PRESSURE: i32 = 1 << 0;
pub const TICK_GATE_ALLOW_STORAGE_GUARDIAN: i32 = 1 << 1;
pub const TICK_GATE_MAY_OBSERVE_DORMANT_APP: i32 = 1 << 2;
pub const TICK_GATE_ALLOW_INACTIVE_APP_STARTUP: i32 = 1 << 3;
pub const TICK_GATE_CAN_OPTIMIZE_THIRD_PARTY_NOW: i32 = 1 << 4;
pub const TICK_GATE_BLOCKED_BY_FOREIGN_EXPERIMENT: i32 = 1 << 5;

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct AiResourceTickGateInput {
    pub config_enabled: u8,
    pub self_optimization_enabled: u8,
    pub recover_interrupted_trials: u8,
    pub game_active: u8,
    pub experiment_active: u8,
    pub experiment_owned_by_maintenance: u8,
    pub has_smoothness: u8,
    pub smoothness_is_normal: u8,
    pub smoothness_game_active: u8,
    pub smoothness_is_fresh_90s: u8,
    pub comparable_quiet_sample: u8,
    pub real_idle: u8,
    pub may_start_optional_work: u8,
    pub reserved: [u8; 3],
    pub load_percent: f64,
    pub smoothness_cpu_load_percent: f64,
    pub smoothness_free_ram_gib: f64,
}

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

mod rules {
    pub(crate) mod cadence;
    pub(crate) mod gates;
    pub(crate) mod tasks;
    pub(crate) mod text;
}

#[cfg(test)]
mod tests;
