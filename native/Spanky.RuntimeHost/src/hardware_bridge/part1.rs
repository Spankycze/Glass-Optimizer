use super::*;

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

pub(super) fn finite(value: Option<f64>) -> Option<f64> {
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

pub(super) fn run_on_mutex_owner(cancellation: CancellationToken) -> io::Result<bool> {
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

pub(super) fn registration_matches_expected(expected: &Option<String>) -> bool {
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
