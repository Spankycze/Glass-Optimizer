use super::*;

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub(super) struct TaskRuntimeRow {
    pub(super) status: i32,
    pub(super) flags: i32,
    pub(super) next_date: f64,
    pub(super) last_date: f64,
}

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

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub(super) enum FeedbackVerdict {
    Collecting,
    Accepted,
    Rejected,
    Unavailable,
}

#[derive(Clone, Copy, Debug)]
pub(super) struct FeedbackEvaluation {
    pub(super) verdict: FeedbackVerdict,
    pub(super) improvement_percent: f64,
    pub(super) improvement_absolute: f64,
}

pub(super) struct ExperimentLease {
    pub(super) _file: File,
}

impl ExperimentLease {
    pub(super) fn try_acquire() -> io::Result<Self> {
        let root = paths::local_app_data_root();
        fs::create_dir_all(&root)?;
        let path = root.join("ai-experiment-global.lock");
        let mut file = OpenOptions::new()
            .read(true)
            .write(true)
            .create(true)
            .truncate(true)
            .share_mode(0)
            .open(path)?;
        writeln!(file, "pid={}", std::process::id())?;
        file.flush()?;
        Ok(Self { _file: file })
    }
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub(super) struct ServiceStatus {
    pub(super) service_type: u32,
    pub(super) current_state: u32,
    pub(super) controls_accepted: u32,
    pub(super) win32_exit_code: u32,
    pub(super) service_specific_exit_code: u32,
    pub(super) check_point: u32,
    pub(super) wait_hint: u32,
}
