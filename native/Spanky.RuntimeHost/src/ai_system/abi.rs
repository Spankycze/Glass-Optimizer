use super::*;

pub(super) type QueryServiceConfig =
    unsafe extern "C" fn(*const u16, *mut u32, *mut u32, *mut i32) -> i32;
pub(super) type ReadServiceRegistry =
    unsafe extern "C" fn(*const u16, u32, *mut u8, usize) -> isize;
pub(super) type ServiceDependents = unsafe extern "C" fn(*const u16, *mut u8, usize) -> isize;
pub(super) type ServiceStatusSnapshot = unsafe extern "C" fn(*mut u8, usize) -> isize;
pub(super) type GetTaskRuntime =
    unsafe extern "C" fn(*const u16, i32, i32, *mut TaskRuntimeRow, i32) -> i32;
pub(super) type SetTaskEnabled = unsafe extern "C" fn(*const u16, i32) -> i32;
pub(super) type ObservationNext = unsafe extern "C" fn(
    u8,
    i64,
    u8,
    i64,
    u8,
    i32,
    u8,
    i64,
    u8,
    u8,
    *mut i64,
    *mut u8,
    *mut i64,
    *mut u8,
    *mut i32,
    *mut u8,
) -> i32;
pub(super) type HasLongStoppedObservation =
    unsafe extern "C" fn(i64, u8, i64, u8, i32, u8, i64) -> i32;
pub(super) type ProbeMustRefresh =
    unsafe extern "C" fn(u8, u8, i64, i64, i32, u8, i64, i64, i32, u8) -> i32;
pub(super) type Feedback =
    unsafe extern "C" fn(f64, i32, f64, u8, f64, u8, f64, *mut FeedbackNativeResult) -> i32;
pub(super) type FeedbackAba = unsafe extern "C" fn(
    f64,
    f64,
    i32,
    f64,
    u8,
    f64,
    u8,
    f64,
    u8,
    f64,
    u8,
    f64,
    *mut FeedbackNativeResult,
) -> i32;

#[derive(Clone, Copy)]
pub(super) struct Abi {
    pub(super) query_service_config: QueryServiceConfig,
    pub(super) read_service_registry: ReadServiceRegistry,
    pub(super) service_dependents: ServiceDependents,
    pub(super) service_status_snapshot: ServiceStatusSnapshot,
    pub(super) get_task_runtime: GetTaskRuntime,
    pub(super) set_task_enabled: SetTaskEnabled,
    pub(super) observation_next: ObservationNext,
    pub(super) has_long_stopped_observation: HasLongStoppedObservation,
    pub(super) probe_must_refresh: ProbeMustRefresh,
    pub(super) feedback: Feedback,
    pub(super) feedback_aba: FeedbackAba,
}

impl Abi {
    pub(super) fn load(native: &NativeCore) -> io::Result<Self> {
        if native.version() < MIN_ABI {
            return Err(io::Error::new(
                io::ErrorKind::Unsupported,
                "NativeCore nesplňuje minimální AI System ABI",
            ));
        }
        Ok(Self {
            query_service_config: native.export("query_service_config")?,
            read_service_registry: native.export("read_service_registry_utf8")?,
            service_dependents: native.export("get_service_dependents_status_utf8")?,
            service_status_snapshot: native.export("get_service_status_snapshot_utf8")?,
            get_task_runtime: native.export("get_task_runtime_list")?,
            set_task_enabled: native.export("set_task_enabled")?,
            observation_next: native.export("ai_observation_next")?,
            has_long_stopped_observation: native.export("ai_has_long_stopped_observation")?,
            probe_must_refresh: native.export("ai_probe_must_refresh")?,
            feedback: native.export("ai_feedback_evaluate")?,
            feedback_aba: native.export("ai_feedback_evaluate_aba")?,
        })
    }
}
