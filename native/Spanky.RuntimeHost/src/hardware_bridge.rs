use std::ffi::OsString;
use std::fs::{self, OpenOptions};
use std::io::{self, Read, Write};
use std::os::windows::ffi::{OsStrExt, OsStringExt};
use std::os::windows::fs::OpenOptionsExt;
use std::path::{Path, PathBuf};
use std::sync::Mutex;
use std::thread;
use std::time::{Duration, Instant};

use serde::{Deserialize, Serialize};
use windows::core::PCWSTR;
use windows::Win32::Globalization::{CompareStringOrdinal, CSTR_EQUAL};
use windows::Win32::Storage::FileSystem::{
    GetFullPathNameW, MoveFileExW, FILE_SHARE_DELETE, FILE_SHARE_READ, FILE_SHARE_WRITE,
    MOVEFILE_REPLACE_EXISTING,
};

use crate::cancel::{CancellationToken, WaitOutcome};
use crate::logging;
use crate::paths;
use crate::process;
use crate::sensors::SensorBackend;
use crate::sync::acquire_named_mutex_cancellable;
use crate::telemetry::CpuTelemetrySample;
use crate::time::DotNetDateTime;
use crate::watchdog::Version;

const CURRENT_SCHEMA_VERSION: i32 = 1;
const METADATA_REFRESH: Duration = Duration::from_millis(200);
const RENAME_ATTEMPTS: u32 = 3;
const BACKOFF_MS: [u64; 3] = [40, 80, 0];
const ERROR_ACCESS_DENIED: i32 = 5;
const ERROR_SHARING_VIOLATION: i32 = 32;
const ERROR_LOCK_VIOLATION: i32 = 33;
const BRIDGE_MUTEX_NAME: &str = r"Global\SpankyhoOptimizer.HardwareTelemetryBridge";

#[derive(Clone, Debug, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "PascalCase")]
pub struct HardwareTelemetryBridgeSnapshot {
    pub updated_utc: DotNetDateTime,
    pub process_id: i32,
    pub version: String,
    pub elevated: bool,
    pub cpu_temp_c: Option<f64>,
    pub cpu_sensor: String,
    pub cpu_name: String,
    pub cpu_load_percent: Option<f64>,
    // Stejná konvence jako managed HardwareTelemetrySnapshot: `…MHz`,
    // ne PascalCase `…Mhz`, jinak druhá strana hodnotu nevidí.
    #[serde(rename = "EffectiveClockMHz")]
    pub effective_clock_mhz: Option<f64>,
    pub package_power_w: Option<f64>,
    #[serde(default)]
    pub schema_version: Option<i32>,
    #[serde(default)]
    pub motherboard_temp_c: Option<f64>,
    #[serde(default)]
    pub motherboard_sensor: Option<String>,
}

impl HardwareTelemetryBridgeSnapshot {
    pub fn build(
        sample: &CpuTelemetrySample,
        version: &str,
        elevated: bool,
        process_id: i32,
    ) -> Self {
        Self {
            updated_utc: DotNetDateTime::utc_now(),
            process_id,
            version: version.to_string(),
            elevated,
            cpu_temp_c: finite(sample.celsius),
            cpu_sensor: sample.temperature_sensor.clone(),
            cpu_name: sample.cpu_name.clone(),
            cpu_load_percent: finite(sample.load_percent),
            effective_clock_mhz: finite(sample.effective_clock_mhz),
            package_power_w: finite(sample.package_power_w),
            schema_version: Some(CURRENT_SCHEMA_VERSION),
            motherboard_temp_c: finite(sample.motherboard_temp_c),
            motherboard_sensor: sample.motherboard_sensor.clone(),
        }
    }

    pub fn to_sample(&self) -> CpuTelemetrySample {
        CpuTelemetrySample {
            celsius: self.cpu_temp_c,
            temperature_sensor: self.cpu_sensor.clone(),
            cpu_name: self.cpu_name.clone(),
            load_percent: self.cpu_load_percent,
            effective_clock_mhz: self.effective_clock_mhz,
            package_power_w: self.package_power_w,
            motherboard_temp_c: self.motherboard_temp_c,
            motherboard_sensor: self.motherboard_sensor.clone(),
        }
    }
}

fn finite(value: Option<f64>) -> Option<f64> {
    value.filter(|value| value.is_finite())
}

pub fn current_version() -> String {
    let mut parts = paths::version().split('.');
    let major = parts.next().unwrap_or("0");
    let minor = parts.next().unwrap_or("0");
    let build = parts.next().unwrap_or("0");
    format!("{major}.{minor}.{build}")
}

pub fn run(cancellation: CancellationToken) -> io::Result<bool> {
    thread::Builder::new()
        .name("Spanky Hardware Bridge Mutex Owner".to_string())
        .spawn(move || run_on_mutex_owner(cancellation))?
        .join()
        .map_err(|payload| {
            io::Error::other(format!(
                "Hardware bridge worker panicked: {}",
                crate::logging::panic_detail_boxed(&payload)
            ))
        })?
}

fn run_on_mutex_owner(cancellation: CancellationToken) -> io::Result<bool> {
    // Lifecycle diagnostics go to the setup module: INFO records for hot
    // hardware modules are dropped outside performance diagnostics, and a
    // silently exiting bridge is undiagnosable (28. 11.).
    if !process::is_local_system().unwrap_or(false) {
        logging::info(
            "setup",
            "HARDWARE_BRIDGE_NON_SYSTEM_EXIT protectedWrites=0 sensorReads=0 mutexOpens=0",
        );
        return Ok(false);
    }

    let Some(mutex) = acquire_named_mutex_cancellable(BRIDGE_MUTEX_NAME, 5_000, &cancellation)?
    else {
        if cancellation.is_cancelled() {
            return Ok(true);
        }
        logging::error(
            "hardware",
            "HARDWARE_BRIDGE_MUTEX_START_TIMEOUT retryByScheduler=true",
            None,
        );
        return Ok(false);
    };
    if cancellation.is_cancelled() {
        mutex.release()?;
        return Ok(true);
    }

    let version = current_version();
    let elevated = process::is_elevated().unwrap_or(false);
    let expected_registration = std::env::current_exe()
        .ok()
        .and_then(|path| registration_value(&path));
    let backend = SensorBackend::new().ok();
    let mut writer = SnapshotWriter::new();
    let mut snapshot_io_failures = 0_u32;
    logging::info(
        "setup",
        format!(
            "HARDWARE_BRIDGE_READY version={version} mode=cpu-only \
             backend={} stamp={:?}",
            backend.is_some(),
            expected_registration,
        ),
    );

    loop {
        let registration_ok = registration_matches_expected(&expected_registration);
        if cancellation.is_cancelled() || !registration_ok {
            logging::info(
                "setup",
                format!(
                    "HARDWARE_BRIDGE_LOOP_BREAK cancelled={} registrationOk={registration_ok}",
                    cancellation.is_cancelled(),
                ),
            );
            break;
        }
        let sample = match backend.as_ref() {
            Some(backend) => backend
                .read()
                .unwrap_or_else(|_| CpuTelemetrySample::unavailable()),
            None => CpuTelemetrySample::unavailable(),
        };
        match writer.write(&HardwareTelemetryBridgeSnapshot::build(
            &sample,
            &version,
            elevated,
            process::current_process_id() as i32,
        )) {
            Ok(_) => {
                if snapshot_io_failures > 0 {
                    logging::info(
                        "hardware",
                        format!(
                            "HARDWARE_BRIDGE_SNAPSHOT_IO_RECOVERED failures={snapshot_io_failures}"
                        ),
                    );
                    snapshot_io_failures = 0;
                }
            }
            Err(error) => {
                snapshot_io_failures = snapshot_io_failures.saturating_add(1);
                if matches!(snapshot_io_failures, 1 | 5) || snapshot_io_failures.is_multiple_of(30)
                {
                    logging::error(
                        "hardware",
                        format!(
                            "HARDWARE_BRIDGE_SNAPSHOT_IO_RETRY failures={snapshot_io_failures}"
                        ),
                        Some(&error),
                    );
                }
            }
        }
        if cancellation.sleep(Duration::from_secs(2)) == WaitOutcome::Cancelled {
            break;
        }
    }
    logging::info(
        "setup",
        format!("HARDWARE_BRIDGE_STOPPED version={version}"),
    );
    mutex.release()?;
    Ok(true)
}

fn registration_matches_expected(expected: &Option<String>) -> bool {
    let Some(expected) = expected else {
        return true;
    };
    let actual = match read_registration(&paths::hardware_bridge_registration_path()) {
        Ok(Some(actual)) => actual,
        Ok(None) | Err(_) => return true,
    };
    let matches = registration_matches(&actual, expected);
    if !matches {
        // A mismatch stops the bridge; without the actual bytes the reason
        // (stale provisioning, path skew, encoding) is undiagnosable.
        logging::info(
            "setup",
            format!(
                "HARDWARE_BRIDGE_REGISTRATION_MISMATCH actual={actual:?} expected={expected:?}"
            ),
        );
    }
    matches
}

pub fn is_current_version_snapshot(
    snapshot: &HardwareTelemetryBridgeSnapshot,
    current_version: &str,
) -> bool {
    snapshot.elevated && snapshot.version.eq_ignore_ascii_case(current_version)
}

pub fn is_snapshot_compatible(
    snapshot: &HardwareTelemetryBridgeSnapshot,
    current_version: &str,
) -> bool {
    if snapshot.schema_version == Some(CURRENT_SCHEMA_VERSION) {
        return true;
    }
    if snapshot.schema_version.is_some_and(|version| version != 0) {
        return false;
    }
    let Some(bridge) = Version::parse(&snapshot.version) else {
        return false;
    };
    let Some(app) = Version::parse(current_version) else {
        return false;
    };
    let Some(minimum) = Version::parse("15.4.594") else {
        return false;
    };
    bridge >= minimum
        && bridge.major() == app.major()
        && bridge.minor() == app.minor()
        && bridge <= app
        && app.build().saturating_sub(bridge.build()) <= 2
}

pub fn try_read_fresh(
    reader: &HardwareTelemetrySnapshotReader,
    max_age_ticks: i64,
    require_current_version: bool,
) -> io::Result<Option<HardwareTelemetryBridgeSnapshot>> {
    let Some(snapshot) = reader.read()? else {
        return Ok(None);
    };
    // Clock-free freshness: the host processes observe a skewed SystemTime
    // (28. 11.), so wall-clock deltas between the bridge and the agent are
    // unreliable. Both file times are OS-stamped and real: the snapshot's
    // write time and the health file the agent touches every tick.
    let Some(snapshot_write) = reader.last_write_utc() else {
        return Ok(None);
    };
    let marker = fs::metadata(paths::fan_agent_file("fan-agent-health.json"))
        .and_then(|metadata| metadata.modified())
        .ok()
        .and_then(DotNetDateTime::from_system_time);
    let Some(marker) = marker else {
        return Ok(None);
    };
    let age = marker.ticks().saturating_sub(snapshot_write.ticks());
    if !snapshot.elevated || age > max_age_ticks {
        return Ok(None);
    }
    let current = current_version();
    let compatible = if require_current_version {
        is_current_version_snapshot(&snapshot, &current)
    } else {
        is_snapshot_compatible(&snapshot, &current)
    };
    Ok(compatible.then_some(snapshot))
}

#[derive(Debug)]
struct CacheState {
    checked: bool,
    next_refresh: Option<Instant>,
    write_utc: Option<DotNetDateTime>,
    length: u64,
    cached: Option<HardwareTelemetryBridgeSnapshot>,
}

pub struct HardwareTelemetrySnapshotReader {
    path: PathBuf,
    state: Mutex<CacheState>,
}

impl HardwareTelemetrySnapshotReader {
    pub fn new(path: PathBuf) -> Self {
        Self {
            path,
            state: Mutex::new(CacheState {
                checked: false,
                next_refresh: None,
                write_utc: None,
                length: 0,
                cached: None,
            }),
        }
    }

    pub fn read(&self) -> io::Result<Option<HardwareTelemetryBridgeSnapshot>> {
        let mut state = self
            .state
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner());
        let now = Instant::now();
        if state.checked && state.next_refresh.is_some_and(|next| now < next) {
            return Ok(state.cached.clone());
        }
        self.refresh_locked(&mut state, now)
    }

    /// OS-stamped write time of the last observed snapshot file; refreshed by
    /// `read`. Real wall-clock reference for freshness comparisons.
    pub fn last_write_utc(&self) -> Option<DotNetDateTime> {
        self.state
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner())
            .write_utc
    }

    fn refresh_locked(
        &self,
        state: &mut CacheState,
        now: Instant,
    ) -> io::Result<Option<HardwareTelemetryBridgeSnapshot>> {
        let metadata = match fs::metadata(&self.path) {
            Ok(metadata) => metadata,
            Err(error) if error.kind() == io::ErrorKind::NotFound => {
                state.checked = true;
                state.next_refresh = Some(now + METADATA_REFRESH);
                state.write_utc = None;
                state.length = 0;
                state.cached = None;
                return Ok(None);
            }
            Err(error) => return Err(error),
        };
        let write_utc =
            DotNetDateTime::from_system_time(metadata.modified()?).ok_or_else(|| {
                io::Error::new(
                    io::ErrorKind::InvalidData,
                    "Hardware bridge timestamp is out of range",
                )
            })?;
        let length = metadata.len();
        state.checked = true;
        state.next_refresh = Some(Instant::now() + METADATA_REFRESH);
        if state.cached.is_some() && state.write_utc == Some(write_utc) && state.length == length {
            return Ok(state.cached.clone());
        }
        let file = OpenOptions::new()
            .read(true)
            .share_mode(FILE_SHARE_READ.0 | FILE_SHARE_WRITE.0 | FILE_SHARE_DELETE.0)
            .open(&self.path)?;
        let mut bytes = Vec::new();
        file.take(length.saturating_add(1))
            .read_to_end(&mut bytes)?;
        if bytes.len() as u64 != length {
            state.checked = false;
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "Hardware bridge snapshot changed while it was being read",
            ));
        }
        let snapshot: HardwareTelemetryBridgeSnapshot =
            serde_json::from_slice(&bytes).map_err(|error| {
                state.checked = false;
                io::Error::new(io::ErrorKind::InvalidData, error)
            })?;
        state.write_utc = Some(write_utc);
        state.length = length;
        state.cached = Some(snapshot.clone());
        Ok(Some(snapshot))
    }
}

pub struct SnapshotWriter {
    folder: PathBuf,
    temp_path: PathBuf,
    final_path: PathBuf,
    ready: bool,
}

impl SnapshotWriter {
    pub fn new() -> Self {
        let folder = paths::hardware_bridge_root();
        Self {
            temp_path: folder.join("hardware-telemetry-bridge.json.tmp"),
            final_path: folder.join("hardware-telemetry-bridge.json"),
            folder,
            ready: false,
        }
    }

    pub fn write(&mut self, snapshot: &HardwareTelemetryBridgeSnapshot) -> io::Result<u32> {
        let bytes = serde_json::to_vec(snapshot)
            .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
        self.write_temp(&bytes)?;
        self.commit()
    }

    fn ensure_ready(&mut self) -> io::Result<()> {
        if self.ready {
            return Ok(());
        }
        fs::create_dir_all(&self.folder).map_err(|error| {
            io::Error::new(
                error.kind(),
                format!("HARDWARE_BRIDGE_SNAPSHOT_IO stage=ensure-directory: {error}"),
            )
        })?;
        self.ready = true;
        Ok(())
    }

    fn write_temp(&mut self, bytes: &[u8]) -> io::Result<()> {
        self.ensure_ready()?;
        let result = self.write_temp_once(bytes);
        if result
            .as_ref()
            .is_err_and(|error| error.kind() == io::ErrorKind::NotFound)
        {
            self.ready = false;
            self.ensure_ready().map_err(|error| {
                io::Error::new(
                    error.kind(),
                    format!("HARDWARE_BRIDGE_SNAPSHOT_IO stage=recreate-directory: {error}"),
                )
            })?;
            return self.write_temp_once(bytes).map_err(|error| {
                io::Error::new(
                    error.kind(),
                    format!("HARDWARE_BRIDGE_SNAPSHOT_IO stage=retry-write-temp: {error}"),
                )
            });
        }
        result.map_err(|error| {
            io::Error::new(
                error.kind(),
                format!("HARDWARE_BRIDGE_SNAPSHOT_IO stage=write-temp: {error}"),
            )
        })
    }

    fn write_temp_once(&self, bytes: &[u8]) -> io::Result<()> {
        let mut file = OpenOptions::new()
            .write(true)
            .create(true)
            .truncate(true)
            .share_mode(FILE_SHARE_READ.0)
            .open(&self.temp_path)?;
        file.write_all(bytes)?;
        file.flush()
    }

    fn commit(&self) -> io::Result<u32> {
        let mut last_error = None;
        for attempt in 1..=RENAME_ATTEMPTS {
            match move_overwrite(&self.temp_path, &self.final_path) {
                Ok(()) => return Ok(attempt),
                Err(error) if is_retryable_move_error(&error) && attempt < RENAME_ATTEMPTS => {
                    thread::sleep(Duration::from_millis(BACKOFF_MS[(attempt - 1) as usize]));
                    last_error = Some(error);
                }
                Err(error) => {
                    return Err(io::Error::new(
                        error.kind(),
                        format!("HARDWARE_BRIDGE_SNAPSHOT_IO stage=atomic-move: {error}"),
                    ));
                }
            }
        }
        Err(io::Error::other(format!(
            "HARDWARE_BRIDGE_SNAPSHOT_IO stage=atomic-move: {}",
            last_error.map_or_else(
                || "unknown move failure".to_string(),
                |error| error.to_string()
            )
        )))
    }
}

impl Default for SnapshotWriter {
    fn default() -> Self {
        Self::new()
    }
}

fn is_retryable_move_error(error: &io::Error) -> bool {
    error.kind() == io::ErrorKind::PermissionDenied
        || matches!(
            win32_error_code(error),
            Some(ERROR_ACCESS_DENIED) | Some(ERROR_SHARING_VIOLATION) | Some(ERROR_LOCK_VIOLATION)
        )
}

// Guard for errors that reach this classifier from outside `move_overwrite`:
// a windows-rs failure carries `HRESULT::from_win32` (0x80070005, -2147024891),
// so comparing bare Win32 numbers alone would miss it.
fn win32_error_code(error: &io::Error) -> Option<i32> {
    error.raw_os_error().map(crate::win32_error::win32_code)
}

fn move_overwrite(temp: &Path, target: &Path) -> io::Result<()> {
    let temp: Vec<u16> = temp
        .as_os_str()
        .encode_wide()
        .chain(std::iter::once(0))
        .collect();
    let target: Vec<u16> = target
        .as_os_str()
        .encode_wide()
        .chain(std::iter::once(0))
        .collect();
    // SAFETY: Oba řetězce jsou null-terminated UTF-16 a cíl leží ve stejném adresáři.
    unsafe {
        MoveFileExW(
            PCWSTR(temp.as_ptr()),
            PCWSTR(target.as_ptr()),
            MOVEFILE_REPLACE_EXISTING,
        )
    }
    .map_err(crate::win32_error::io_error)
}

pub fn registration_value(runtime_host_path: &Path) -> Option<String> {
    if runtime_host_path.as_os_str().is_empty() {
        return None;
    }
    let full = full_path(runtime_host_path)?;
    Some(format!("{}|{}", current_version(), full.display()))
}

pub fn is_trusted_source_path(runtime_host_path: &Path) -> bool {
    if runtime_host_path.as_os_str().is_empty() {
        return false;
    }
    let Some(full) = full_path(runtime_host_path) else {
        return false;
    };
    // The installer places the host in `Program Files\Spankyho Optimizer`, so
    // the comparison starts from the bare Program Files directory.
    [paths::program_files_base(), paths::program_files_x86_base()]
        .iter()
        .any(|root| {
            let approved = root
                .join("Spankyho Optimizer")
                .join("SpankyhoOptimizer.RuntimeHost.exe");
            full_path(&approved).is_some_and(|approved| paths_equal_ignore_case(&approved, &full))
        })
}

fn full_path(path: &Path) -> Option<PathBuf> {
    // GetFullPathNameW expects a NUL-terminated input; without it the call
    // reads past the buffer and the returned path carries heap garbage
    // (28. 11.: the bridge stamp ended with garbage and never matched).
    let wide: Vec<u16> = path.as_os_str().encode_wide().chain(Some(0)).collect();
    let mut buffer = vec![0_u16; 32_768];
    let length = unsafe { GetFullPathNameW(PCWSTR(wide.as_ptr()), Some(&mut buffer), None) };
    if length == 0 || length as usize >= buffer.len() {
        return None;
    }
    Some(PathBuf::from(OsString::from_wide(
        &buffer[..length as usize],
    )))
}

fn paths_equal_ignore_case(left: &Path, right: &Path) -> bool {
    let left: Vec<u16> = left.as_os_str().encode_wide().collect();
    let right: Vec<u16> = right.as_os_str().encode_wide().collect();
    // SAFETY: Oba UTF-16 řetězce zůstávají živé po celé dobu porovnání.
    let result = unsafe { CompareStringOrdinal(&left, &right, true) };
    result == CSTR_EQUAL
}

pub fn read_registration(path: &Path) -> io::Result<Option<String>> {
    const MAX_BYTES: usize = 32 * 1024;
    let mut file = match fs::File::open(path) {
        Ok(file) => file,
        // A missing stamp is a real "no registration" verdict, distinct from
        // an empty file: the bridge loop must keep running over one and the
        // provisioning may create the task on a fresh machine.
        Err(error) if error.kind() == io::ErrorKind::NotFound => return Ok(None),
        Err(error) => return Err(error),
    };
    let mut bytes = Vec::new();
    std::io::Read::by_ref(&mut file)
        .take((MAX_BYTES + 1) as u64)
        .read_to_end(&mut bytes)?;
    if bytes.len() > MAX_BYTES {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "hardware bridge registration exceeds the size limit",
        ));
    }
    let value = String::from_utf8(bytes)
        .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
    Ok(Some(value.trim().to_string()))
}

pub fn registration_matches(actual: &str, expected: &str) -> bool {
    let actual: Vec<u16> = actual.encode_utf16().collect();
    let expected: Vec<u16> = expected.encode_utf16().collect();
    // SAFETY: Oba UTF-16 řetězce zůstávají živé po celé dobu porovnání.
    let result = unsafe { CompareStringOrdinal(&actual, &expected, true) };
    result == CSTR_EQUAL
}

#[cfg(test)]
mod tests;
