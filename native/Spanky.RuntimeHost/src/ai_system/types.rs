use crate::ai_system_types::AiSystemRuntimeConfig;
use crate::time::DotNetDateTime;

#[derive(Clone, Debug)]
pub struct AiSystemTickInput {
    pub config: Option<AiSystemRuntimeConfig>,
    pub cpu_load_percent: f64,
    pub game_active: bool,
    pub real_idle: bool,
    pub smoothness_allows_experiment: bool,
    pub scheduler_allows_priority_trial: bool,
    pub available_ram_mib: Option<f64>,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub(super) struct TaskRuntimeRow {
    pub(super) status: i32,
    pub(super) flags: i32,
    pub(super) next_date: f64,
    pub(super) last_date: f64,
}

const _: () = assert!(std::mem::size_of::<TaskRuntimeRow>() == 24);

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub(super) struct FeedbackNativeResult {
    pub(super) ready: i32,
    pub(super) accepted: i32,
    pub(super) reason: i32,
    pub(super) range_reason: i32,
    pub(super) improvement_percent: f64,
    pub(super) improvement_absolute: f64,
    pub(super) candidate: f64,
    pub(super) reference: f64,
    pub(super) median_improvement: f64,
    pub(super) spread: f64,
    pub(super) allowed: f64,
}

const _: () = assert!(std::mem::size_of::<FeedbackNativeResult>() == 72);

#[derive(Clone, Debug)]
pub(super) struct ServiceObservation {
    pub(super) status: u32,
    pub(super) controls_accepted: u32,
    pub(super) start: i32,
}

#[derive(Clone, Debug)]
pub(super) struct TaskObservation {
    pub(super) enabled: bool,
    pub(super) running: bool,
    pub(super) next_run: Option<DotNetDateTime>,
    pub(super) last_run: Option<DotNetDateTime>,
}

#[derive(Clone, Debug)]
pub(super) struct DriverObservation {
    pub(super) status: u32,
    pub(super) start: i32,
    pub(super) service_type: u32,
    pub(super) attached: bool,
}
