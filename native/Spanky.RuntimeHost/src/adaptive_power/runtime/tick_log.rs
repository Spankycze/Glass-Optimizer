use std::io;

use super::{AdaptivePowerRuntimeService, STATUS_RETRY_TICKS};
use crate::lianli_hid;
use crate::logging;
use crate::native::AiWorkloadClass;
use crate::telemetry::CpuTelemetrySample;
use crate::time::{DotNetDateTime, TICKS_PER_SECOND};

/// Co tick zaloguje: telemetrii do kanálu hardware a limit chlazení pro AUTO65.
pub(super) struct TickLogInput<'a> {
    pub(super) telemetry: &'a CpuTelemetrySample,
    pub(super) fan_rpms: Option<[i32; lianli_hid::PHYSICAL_FAN_CHANNELS]>,
    pub(super) auto65_enabled: bool,
    pub(super) load: f64,
    pub(super) raw_load: f64,
    pub(super) real_idle: bool,
    pub(super) workload: AiWorkloadClass,
    pub(super) observed_workload: AiWorkloadClass,
}

impl AdaptivePowerRuntimeService {
    pub(super) fn record_tick_log(&mut self, input: &TickLogInput<'_>) -> io::Result<()> {
        let telemetry = input.telemetry;
        let load = input.load;
        let raw_load = input.raw_load;
        let real_idle = input.real_idle;
        let workload = input.workload;
        let observed_workload = input.observed_workload;
        let fan_rpms = input.fan_rpms;
        let log_now = DotNetDateTime::utc_now();
        // Obě brány dosud počítaly prostý rozdíl stěnových časů, kdežto zbytek
        // souboru používá `power_wall_clock_due`. Zadní skok hodin (korekce NTP,
        // ruční oprava data) dal záporný rozdíl a stopa ztichla po celou dobu
        // korekce; helper má pro `now < previous` větev „ihned“.
        if self.native.power_wall_clock_due(
            log_now.ticks(),
            self.last_log_utc.ticks(),
            STATUS_RETRY_TICKS,
            false,
        )? {
            logging::info(
                "hardware",
                format!(
                    "CPU_RUNTIME temp={:?}C load={load:.1}% raw={raw_load:.1}% clock={:?}MHz power={:?}W realIdle={real_idle} workload={} observed={} mode={} blocker={}",
                    telemetry.celsius,
                    telemetry.effective_clock_mhz,
                    telemetry.package_power_w,
                    workload.name(),
                    observed_workload.name(),
                    self.mode.name(),
                    self.last_blocker
                ),
            );
            self.last_log_utc = log_now;
        }
        if input.auto65_enabled {
            if let (Some(celsius), Some(max_fan)) = (
                telemetry.celsius.filter(|&temperature| temperature >= 68.0),
                fan_rpms
                    .and_then(|rpms| rpms.iter().copied().max())
                    .filter(|&rpm| rpm >= 1850),
            ) {
                if self.native.power_wall_clock_due(
                    log_now.ticks(),
                    self.last_cooling_limit_log_utc.ticks(),
                    2 * 60 * TICKS_PER_SECOND,
                    false,
                )? {
                    logging::info(
                        "lianli",
                        format!(
                            "AUTO65_COOLING_LIMIT temp={celsius:.1}C maxFan={max_fan}rpm cpuPerfUncapped=true"
                        ),
                    );
                    self.last_cooling_limit_log_utc = log_now;
                }
            }
        }
        Ok(())
    }
}
