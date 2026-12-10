use super::*;
use super::part2::*;

impl SensorBackend {
    pub fn new() -> io::Result<Self> {
        let identity = read_identity()?;
        let cpu = match identity.vendor.as_str() {
            "AuthenticAMD" if (0x17..=0x1A).contains(&identity.family) => {
                CpuBackend::Amd(AmdFamily17::new(&identity)?)
            }
            "GenuineIntel" => CpuBackend::Intel(IntelSensors::new(&identity)?),
            _ => {
                return Err(io::Error::new(
                    io::ErrorKind::Unsupported,
                    format!(
                        "Procesor {} (rodina {}) nemá podporovaný read-only senzorový backend",
                        identity.name, identity.family
                    ),
                ));
            }
        };
        let motherboard = MotherboardSensors::probe();
        Ok(Self {
            identity,
            state: Mutex::new(SensorState {
                cpu,
                motherboard,
                load: CpuLoadSampler::default(),
            }),
        })
    }

    pub fn cpu_name(&self) -> &str {
        &self.identity.name
    }

    pub fn read(&self) -> io::Result<CpuTelemetrySample> {
        let mut state = self
            .state
            .lock()
            .map_err(|_| io::Error::other("Senorový stav je otrávený"))?;
        let load_percent = state.load.sample();
        let (celsius, sensor_name, effective_clock_mhz, package_power_w) = match &mut state.cpu {
            CpuBackend::Amd(amd) => (
                amd.read_temperature(),
                "CPU Core (Tctl/Tdie)",
                amd.read_effective_clock(&self.identity.processors),
                amd.read_package_power(),
            ),
            CpuBackend::Intel(intel) => (
                intel.read_temperature(&self.identity.processors),
                intel.temperature_sensor(),
                intel.read_effective_clock(&self.identity),
                intel.read_package_power(),
            ),
        };
        let celsius = celsius
            .filter(|value| value.is_finite() && *value > 5.0 && *value < 150.0)
            .map(|value| (value * 10.0).round_ties_even() / 10.0);
        let motherboard = state.motherboard.read().and_then(|(value, name)| {
            value
                .is_finite()
                .then_some(value)
                .filter(|value| *value > 5.0 && *value < 125.0)
                .map(|value| ((value * 10.0).round_ties_even() / 10.0, name.to_string()))
        });
        let sample = CpuTelemetrySample {
            temperature_sensor: if celsius.is_some() {
                sensor_name.to_string()
            } else {
                "CPU senzor nedostupný".to_string()
            },
            cpu_name: self.identity.name.clone(),
            celsius,
            load_percent: load_percent
                .filter(|value| value.is_finite() && (0.0..=100.0).contains(value))
                .map(|value| (value * 10.0).round_ties_even() / 10.0),
            effective_clock_mhz: effective_clock_mhz
                .filter(|value| value.is_finite() && *value > 100.0 && *value < 10_000.0),
            package_power_w: package_power_w
                .filter(|value| value.is_finite() && *value > 0.0 && *value < 1000.0)
                .map(|value| (value * 10.0).round_ties_even() / 10.0),
            motherboard_temp_c: motherboard.as_ref().map(|(value, _)| *value),
            motherboard_sensor: motherboard.map(|(_, name)| name),
        };
        Ok(sample)
    }
}

impl AmdFamily17 {
    pub(super) fn new(identity: &CpuIdentity) -> io::Result<Self> {
        let pawn = PawnIo::load("AMDFamily17")?;
        let power_processor = identity.processors.first().copied().ok_or_else(|| {
            io::Error::other("AMD backend nemá žádný logický procesor pro čtení energie")
        })?;
        Ok(Self {
            pawn,
            power_processor,
            last_power: None,
            counters: vec![None; identity.processors.len()],
        })
    }

    pub(super) fn read_msr(&self, index: u32) -> io::Result<u64> {
        let values = self
            .pawn
            .execute("ioctl_read_msr", &[i64::from(index)], 1)?;
        let value = values.first().copied().ok_or_else(|| {
            io::Error::new(io::ErrorKind::InvalidData, "PawnIO nevrátil hodnotu MSR")
        })?;
        Ok(value as u64)
    }

    pub(super) fn read_temperature(&self) -> Option<f64> {
        let _guard = acquire_named_mutex_world(r"Global\Access_PCI", 10).ok()??;
        let values = self
            .pawn
            .execute("ioctl_read_smn", &[i64::from(SMN_TCON_CUR_TMP)], 1)
            .ok()?;
        let raw = u32::try_from(values.first().copied()?).ok()?;
        let has_offset =
            (raw & TEMP_RANGE_SEL_MASK) != 0 || (raw & TEMP_TJ_SEL_MASK) == TEMP_TJ_SEL_MASK;
        let mut temperature = f64::from((raw >> 21) * 125) * 0.001;
        if has_offset {
            temperature -= 49.0;
        }
        Some(temperature)
    }

    pub(super) fn read_effective_clock(&mut self, processors: &[LogicalProcessor]) -> Option<f64> {
        let mut per_core: Vec<(u32, u32, Vec<Option<f64>>)> = Vec::new();
        for (slot, processor) in processors.iter().copied().enumerate() {
            let Some(previous) = self.counters.get(slot).copied().flatten() else {
                self.counters[slot] = self.read_counter(processor).ok();
                continue;
            };
            let current = match self.read_counter(processor) {
                Ok(current) => current,
                Err(_) => {
                    self.counters[slot] = None;
                    continue;
                }
            };
            self.counters[slot] = Some(current);
            let clock = effective_clock(previous, current);
            push_core_clock(&mut per_core, processor, clock);
        }
        average_core_clocks(per_core)
    }

    pub(super) fn read_counter(&self, processor: LogicalProcessor) -> io::Result<CounterSample> {
        let _affinity = ThreadAffinity::set(processor.group, processor.index)?;
        let at = Instant::now();
        let mperf = self.read_msr(MSR_MPERF_RO)?;
        let aperf = self.read_msr(MSR_APERF_RO)?;
        Ok(CounterSample { at, mperf, aperf })
    }

    pub(super) fn read_package_power(&mut self) -> Option<f64> {
        let _affinity =
            ThreadAffinity::set(self.power_processor.group, self.power_processor.index).ok()?;
        let unit = self.read_msr(MSR_PWR_UNIT).ok()?;
        let energy = self.read_msr(MSR_PKG_ENERGY_STAT).ok()? as u32;
        let at = Instant::now();
        let Some((previous_at, previous_energy)) = self.last_power else {
            self.last_power = Some((at, energy));
            return None;
        };
        self.last_power = Some((at, energy));
        let seconds = at.saturating_duration_since(previous_at).as_secs_f64();
        if seconds <= 0.0 {
            return None;
        }
        let exponent = ((unit >> 8) & 0x1F) as i32;
        if exponent > 31 {
            return None;
        }
        let delta = if previous_energy <= energy {
            energy - previous_energy
        } else {
            u32::MAX - previous_energy + energy
        };
        Some(2_f64.powi(-exponent) * f64::from(delta) / seconds)
    }
}

/// Groups one measured clock under its physical core, keeping thread order.
pub(crate) fn push_core_clock(
    per_core: &mut Vec<(u32, u32, Vec<Option<f64>>)>,
    processor: LogicalProcessor,
    clock: Option<f64>,
) {
    let core = per_core
        .iter_mut()
        .find(|(node, id, _)| *node == processor.node_id && *id == processor.core_id);
    match core {
        Some((_, _, values)) => values.push(clock),
        None => per_core.push((processor.node_id, processor.core_id, vec![clock])),
    }
}

/// Mean of the per-core means; `None` when no core produced a usable clock.
pub(crate) fn average_core_clocks(per_core: Vec<(u32, u32, Vec<Option<f64>>)>) -> Option<f64> {
    let mut total = 0.0;
    let mut cores = 0.0;
    for (_, _, threads) in per_core {
        let valid: Vec<f64> = threads.into_iter().flatten().collect();
        if valid.is_empty() {
            continue;
        }
        total += valid.iter().sum::<f64>() / valid.len() as f64;
        cores += 1.0;
    }
    (cores > 0.0).then(|| (total / cores).round())
}

pub(super) fn effective_clock(previous: CounterSample, current: CounterSample) -> Option<f64> {
    if current.mperf < previous.mperf || current.aperf < previous.aperf || current.at <= previous.at
    {
        return None;
    }
    let mperf = current.mperf - previous.mperf;
    let aperf = current.aperf - previous.aperf;
    if mperf == 0 || aperf == 0 || mperf > MAX_COUNTER_DELTA || aperf > MAX_COUNTER_DELTA {
        return None;
    }
    let milliseconds = current.at.duration_since(previous.at).as_secs_f64() * 1000.0;
    (milliseconds > 0.0).then(|| (aperf as f64 / (milliseconds * 1000.0)).round())
}

impl CpuLoadSampler {
    pub(super) fn sample(&mut self) -> Option<f64> {
        let mut idle = FILETIME::default();
        let mut kernel = FILETIME::default();
        let mut user = FILETIME::default();
        // SAFETY: Tři výstupní struktury mají platnou adresu a odpovídající velikost.
        if unsafe { GetSystemTimes(Some(&mut idle), Some(&mut kernel), Some(&mut user)) }.is_err() {
            return None;
        }
        let current = (filetime(idle), filetime(kernel), filetime(user));
        let previous = self.previous.replace(current)?;
        let (idle_now, kernel_now, user_now) = current;
        let (idle_before, kernel_before, user_before) = previous;
        let total = (kernel_now - kernel_before) + (user_now - user_before);
        if total == 0 {
            return None;
        }
        let idle_delta = idle_now.saturating_sub(idle_before).min(total);
        Some(((total - idle_delta) as f64 / total as f64 * 100.0).clamp(0.0, 100.0))
    }
}

pub(super) fn filetime(value: FILETIME) -> u64 {
    (u64::from(value.dwHighDateTime) << 32) | u64::from(value.dwLowDateTime)
}
