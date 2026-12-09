use std::io;

use crate::ai_system_win32::{wide, ServiceRegistryRow};
use crate::native::{NativeCore, MIN_ABI};

use super::feedback::{classify_feedback, FeedbackEvaluation, FeedbackVerdict};
use super::registry::{parse_service_dependents, parse_service_registry, read_utf8_snapshot};
use super::time::ole_date_to_utc;
use super::types::{FeedbackNativeResult, TaskObservation, TaskRuntimeRow};
use super::AiSystemResourceManagerService;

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

impl AiSystemResourceManagerService {
    pub(super) fn abi(&self) -> io::Result<Abi> {
        self.abi.ok_or_else(|| {
            io::Error::new(
                io::ErrorKind::Unsupported,
                self.abi_error
                    .clone()
                    .unwrap_or_else(|| "NativeCore AI System exporty nejsou dostupné".to_string()),
            )
        })
    }

    pub(super) fn read_service_registry(&self, name: &str) -> io::Result<ServiceRegistryRow> {
        let abi = self.abi()?;
        let packed = wide(name);
        let payload = read_utf8_snapshot(
            |buffer, capacity| unsafe {
                (abi.read_service_registry)(packed.as_ptr(), 0x1f, buffer, capacity)
            },
            64 * 1024,
        )?;
        parse_service_registry(name, &payload)
    }

    pub(super) fn query_service_config(&self, name: &str) -> io::Result<(u32, u32)> {
        let abi = self.abi()?;
        let packed = wide(name);
        let mut service_type = 0_u32;
        let mut start = 0_u32;
        let mut error = 0_i32;
        let ok = unsafe {
            (abi.query_service_config)(packed.as_ptr(), &mut service_type, &mut start, &mut error)
        };
        if ok == 0 || error != 0 {
            return Err(io::Error::other(format!(
                "NativeCore nemohl číst konfiguraci služby {name:?} (HRESULT {error})"
            )));
        }
        Ok((service_type, start))
    }

    pub(super) fn service_dependents(&self, name: &str) -> io::Result<Vec<u32>> {
        let abi = self.abi()?;
        let packed = wide(name);
        let payload = read_utf8_snapshot(
            |buffer, capacity| unsafe {
                (abi.service_dependents)(packed.as_ptr(), buffer, capacity)
            },
            4 * 1024 * 1024,
        )?;
        parse_service_dependents(&payload)
    }

    pub(super) fn task_runtime(&self, path: &str) -> io::Result<TaskObservation> {
        let abi = self.abi()?;
        let packed = wide(path);
        let mut row = TaskRuntimeRow::default();
        let status = unsafe {
            (abi.get_task_runtime)(
                packed.as_ptr(),
                packed.len() as i32,
                1,
                &mut row,
                std::mem::size_of::<TaskRuntimeRow>() as i32,
            )
        };
        if status != 0 || row.status != 0 {
            return Err(io::Error::other(format!(
                "Task Scheduler odmítl čtení {path:?} (status {status}, row {})",
                row.status
            )));
        }
        Ok(TaskObservation {
            enabled: row.flags & 1 != 0,
            running: row.flags & 2 != 0,
            next_run: ole_date_to_utc(row.next_date),
            last_run: ole_date_to_utc(row.last_date),
        })
    }

    pub(super) fn set_task_enabled(&self, path: &str, enabled: bool) -> io::Result<()> {
        let abi = self.abi()?;
        let packed = wide(path);
        let code = unsafe { (abi.set_task_enabled)(packed.as_ptr(), i32::from(enabled)) };
        if code != 0 {
            return Err(io::Error::other(format!(
                "Task Scheduler odmítl změnu Enabled={enabled} pro {path:?}: {code:#010x}"
            )));
        }
        Ok(())
    }

    pub(super) fn feedback(
        &self,
        baseline: f64,
        samples: i32,
        total: f64,
        minimum: Option<f64>,
        maximum: Option<f64>,
    ) -> io::Result<FeedbackEvaluation> {
        let abi = self.abi()?;
        let mut result = FeedbackNativeResult::default();
        let status = unsafe {
            (abi.feedback)(
                baseline,
                samples,
                total,
                u8::from(minimum.is_some()),
                minimum.unwrap_or(0.0),
                u8::from(maximum.is_some()),
                maximum.unwrap_or(0.0),
                &mut result,
            )
        };
        if status != 0 {
            return Ok(FeedbackEvaluation {
                verdict: FeedbackVerdict::Unavailable,
                improvement_percent: 0.0,
                improvement_absolute: 0.0,
            });
        }
        Ok(classify_feedback(result, false))
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "osm naměřených vstupů jedné A/B/reference evaluace; struktura by byla vrstva navíc"
    )]
    pub(super) fn feedback_aba(
        &self,
        baseline: f64,
        candidate: f64,
        samples: i32,
        total: f64,
        candidate_min: Option<f64>,
        candidate_max: Option<f64>,
        reference_min: Option<f64>,
        reference_max: Option<f64>,
    ) -> io::Result<FeedbackEvaluation> {
        let abi = self.abi()?;
        let mut result = FeedbackNativeResult::default();
        let status = unsafe {
            (abi.feedback_aba)(
                baseline,
                candidate,
                samples,
                total,
                u8::from(candidate_min.is_some()),
                candidate_min.unwrap_or(0.0),
                u8::from(candidate_max.is_some()),
                candidate_max.unwrap_or(0.0),
                u8::from(reference_min.is_some()),
                reference_min.unwrap_or(0.0),
                u8::from(reference_max.is_some()),
                reference_max.unwrap_or(0.0),
                &mut result,
            )
        };
        if status != 0 {
            return Ok(FeedbackEvaluation {
                verdict: FeedbackVerdict::Unavailable,
                improvement_percent: 0.0,
                improvement_absolute: 0.0,
            });
        }
        Ok(classify_feedback(result, true))
    }
}
