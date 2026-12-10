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

pub struct SnapshotWriter {
    folder: PathBuf,
    temp_path: PathBuf,
    final_path: PathBuf,
    ready: bool,
}

#[cfg(test)]
mod tests;

mod part1;
mod part2;

#[allow(unused_imports)]
pub use part1::{
    current_version, is_current_version_snapshot, is_snapshot_compatible, run, try_read_fresh,
};
#[allow(unused_imports)]
pub use part2::{
    is_trusted_source_path, read_registration, registration_matches, registration_value,
};
