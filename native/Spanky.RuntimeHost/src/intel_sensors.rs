use std::io;
use std::time::Instant;

use crate::pawnio::PawnIo;
use crate::sensors::{
    cpuid, CounterSample, CpuIdentity, LogicalProcessor, ThreadAffinity, MAX_COUNTER_DELTA,
};

const MSR_IA32_PACKAGE_THERM_STATUS: u32 = 0x01B1;
const MSR_IA32_THERM_STATUS: u32 = 0x019C;
const MSR_IA32_TEMPERATURE_TARGET: u32 = 0x01A2;
const MSR_PKG_ENERGY_STATUS: u32 = 0x0611;
const MSR_RAPL_POWER_UNIT: u32 = 0x0606;
const MSR_IA32_MPERF: u32 = 0x00E7;
const MSR_IA32_APERF: u32 = 0x00E8;
const MIN_POWER_INTERVAL_SECONDS: f64 = 0.01;

pub(crate) struct IntelSensors {
    pawn: PawnIo,
    model: u32,
    temperature: TemperatureMode,
    power_processor: LogicalProcessor,
    rapl_multiplier: Option<f64>,
    last_power: Option<(Instant, u32)>,
    base_clock_mhz: Option<f64>,
    counters: Vec<Option<CounterSample>>,
}

enum TemperatureMode {
    Package { tj_max: u32 },
    CoreAverage { tj_max: Vec<Option<u32>> },
}

impl IntelSensors {
    pub(crate) fn new(identity: &CpuIdentity) -> io::Result<Self> {
        if identity.vendor.as_str() != "GenuineIntel"
            || identity.family != 0x06
            || !identity.msr_supported
        {
            return Err(unsupported(identity, "není podporován Intel MSR backend"));
        }

        let package_dts = identity.thermal_features & (1 << 6) != 0;
        let core_dts = identity.thermal_features & 1 != 0;
        if !package_dts && !core_dts {
            return Err(unsupported(
                identity,
                "CPUID nehlásí podporu digitálního teplotního senzoru",
            ));
        }

        let pawn = PawnIo::load("IntelMSR").map_err(|error| {
            if error.kind() == io::ErrorKind::NotFound {
                unsupported(identity, "PawnIO modul IntelMSR není dostupný")
            } else {
                error
            }
        })?;
        let power_processor = identity.processors.first().copied().ok_or_else(|| {
            io::Error::other("Intel backend nemá žádný logický procesor pro čtení MSR")
        })?;
        let temperature = if package_dts {
            TemperatureMode::Package {
                tj_max: read_tj_max(&pawn, power_processor)?,
            }
        } else {
            let mut values = Vec::with_capacity(identity.processors.len());
            for processor in identity.processors.iter().copied() {
                values.push(read_tj_max(&pawn, processor).ok());
            }
            if values.iter().flatten().next().is_none() {
                return Err(unsupported(
                    identity,
                    "Intel teplotní target MSR není spolehlivě čitelný",
                ));
            }
            TemperatureMode::CoreAverage { tj_max: values }
        };

        let mut sensors = Self {
            pawn,
            model: identity.model,
            temperature,
            power_processor,
            rapl_multiplier: None,
            last_power: None,
            base_clock_mhz: intel_base_clock_mhz(identity),
            counters: vec![None; identity.processors.len()],
        };
        sensors.rapl_multiplier = sensors.probe_rapl().ok();
        Ok(sensors)
    }

    pub(crate) fn temperature_sensor(&self) -> &'static str {
        match &self.temperature {
            TemperatureMode::Package { .. } => "CPU Package",
            TemperatureMode::CoreAverage { .. } => "CPU Core Average",
        }
    }

    pub(crate) fn read_temperature(&self, processors: &[LogicalProcessor]) -> Option<f64> {
        match &self.temperature {
            TemperatureMode::Package { tj_max } => {
                let _affinity =
                    ThreadAffinity::set(self.power_processor.group, self.power_processor.index)
                        .ok()?;
                read_dts_temperature(&self.pawn, MSR_IA32_PACKAGE_THERM_STATUS, *tj_max)
            }
            TemperatureMode::CoreAverage { tj_max } => {
                let mut total = 0.0;
                let mut count = 0.0;
                for (processor, target) in processors.iter().copied().zip(tj_max.iter().copied()) {
                    let Some(target) = target else {
                        continue;
                    };
                    let Ok(_affinity) = ThreadAffinity::set(processor.group, processor.index)
                    else {
                        continue;
                    };
                    if let Some(value) =
                        read_dts_temperature(&self.pawn, MSR_IA32_THERM_STATUS, target)
                    {
                        total += value;
                        count += 1.0;
                    }
                }
                (count > 0.0).then(|| total / count)
            }
        }
    }

    pub(crate) fn read_effective_clock(&mut self, identity: &CpuIdentity) -> Option<f64> {
        let base_clock_mhz = self.base_clock_mhz?;
        if !identity.topology_reliable {
            return None;
        }

        let mut per_core: Vec<(u32, u32, Vec<Option<f64>>)> = Vec::new();
        for (slot, processor) in identity.processors.iter().copied().enumerate() {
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
            let clock = intel_effective_clock(previous, current, base_clock_mhz);
            let core = per_core
                .iter_mut()
                .find(|(node, id, _)| *node == processor.node_id && *id == processor.core_id);
            if let Some((_, _, values)) = core {
                values.push(clock);
            } else {
                per_core.push((processor.node_id, processor.core_id, vec![clock]));
            }
        }
        if per_core.is_empty() {
            return None;
        }

        let mut total = 0.0;
        let mut cores = 0.0;
        for (_, _, threads) in per_core {
            let valid: Vec<f64> = threads.into_iter().flatten().collect();
            if !valid.is_empty() {
                total += valid.iter().sum::<f64>() / valid.len() as f64;
                cores += 1.0;
            }
        }
        (cores > 0.0).then(|| (total / cores).round())
    }

    pub(crate) fn read_package_power(&mut self) -> Option<f64> {
        let multiplier = self.rapl_multiplier?;
        let _affinity =
            ThreadAffinity::set(self.power_processor.group, self.power_processor.index).ok()?;
        let energy = self.read_msr(MSR_PKG_ENERGY_STATUS).ok()? as u32;
        let at = Instant::now();
        let Some((previous_at, previous_energy)) = self.last_power else {
            self.last_power = Some((at, energy));
            return None;
        };
        self.last_power = Some((at, energy));

        let seconds = at.saturating_duration_since(previous_at).as_secs_f64();
        if seconds < MIN_POWER_INTERVAL_SECONDS {
            return None;
        }
        let delta = if previous_energy <= energy {
            energy - previous_energy
        } else {
            u32::MAX - previous_energy + energy
        };
        let power = multiplier * f64::from(delta) / seconds;
        power.is_finite().then_some(power)
    }

    fn probe_rapl(&self) -> io::Result<f64> {
        let _affinity =
            ThreadAffinity::set(self.power_processor.group, self.power_processor.index)?;
        let unit = self.read_msr(MSR_RAPL_POWER_UNIT)?;
        let _energy = self.read_msr(MSR_PKG_ENERGY_STATUS)?;
        if unit == 0 {
            return Err(io::Error::new(
                io::ErrorKind::Unsupported,
                "Intel RAPL power unit není dostupný",
            ));
        }
        let exponent = ((unit >> 8) & 0x1F) as i32;
        let inverse_units = matches!(self.model, 0x37 | 0x4A | 0x4C | 0x4D | 0x5A | 0x5D);
        let multiplier = if inverse_units {
            1.0e-6 * 2_f64.powi(exponent)
        } else {
            2_f64.powi(-exponent)
        };
        (multiplier.is_finite() && multiplier > 0.0)
            .then_some(multiplier)
            .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidData, "Neplatná RAPL jednotka"))
    }

    fn read_counter(&self, processor: LogicalProcessor) -> io::Result<CounterSample> {
        let _affinity = ThreadAffinity::set(processor.group, processor.index)?;
        let at = Instant::now();
        let mperf = self.read_msr(MSR_IA32_MPERF)?;
        let aperf = self.read_msr(MSR_IA32_APERF)?;
        Ok(CounterSample { at, mperf, aperf })
    }

    fn read_msr(&self, index: u32) -> io::Result<u64> {
        read_msr_value(&self.pawn, index)
    }
}

fn read_tj_max(pawn: &PawnIo, processor: LogicalProcessor) -> io::Result<u32> {
    let _affinity = ThreadAffinity::set(processor.group, processor.index)?;
    let target = read_msr_value(pawn, MSR_IA32_TEMPERATURE_TARGET)?;
    let tj_max = ((target >> 16) & 0xFF) as u32;
    if !(40..=150).contains(&tj_max) {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "Intel MSR vrátil neplatnou hodnotu TjMax",
        ));
    }
    Ok(tj_max)
}

fn read_msr_value(pawn: &PawnIo, index: u32) -> io::Result<u64> {
    let values = pawn.execute("ioctl_read_msr", &[i64::from(index)], 1)?;
    let value = values.first().copied().ok_or_else(|| {
        io::Error::new(
            io::ErrorKind::InvalidData,
            "PawnIO nevrátil hodnotu Intel MSR",
        )
    })?;
    Ok(value as u64)
}

fn read_dts_temperature(pawn: &PawnIo, status_msr: u32, tj_max: u32) -> Option<f64> {
    let values = pawn
        .execute("ioctl_read_msr", &[i64::from(status_msr)], 1)
        .ok()?;
    let status = values.first().copied()? as u32;
    if status & (1 << 31) == 0 {
        return None;
    }
    let delta = (status >> 16) & 0x7F;
    Some(f64::from(tj_max.saturating_sub(delta)))
}

fn intel_base_clock_mhz(identity: &CpuIdentity) -> Option<f64> {
    if identity.basic_leaf_max < 0x15 || !identity.topology_reliable {
        return None;
    }
    let leaf = cpuid(0x15, 0);
    if leaf.eax == 0 || leaf.ebx == 0 || leaf.ecx == 0 {
        return None;
    }
    let hz = u128::from(leaf.ecx) * u128::from(leaf.ebx) / u128::from(leaf.eax);
    let mhz = hz as f64 / 1_000_000.0;
    (mhz.is_finite() && (100.0..=10_000.0).contains(&mhz)).then_some(mhz)
}

fn intel_effective_clock(
    previous: CounterSample,
    current: CounterSample,
    base_clock_mhz: f64,
) -> Option<f64> {
    if current.mperf < previous.mperf || current.aperf < previous.aperf {
        return None;
    }
    let mperf = current.mperf - previous.mperf;
    let aperf = current.aperf - previous.aperf;
    if mperf == 0
        || aperf == 0
        || mperf > MAX_COUNTER_DELTA
        || aperf > MAX_COUNTER_DELTA
        || aperf > mperf.saturating_mul(8)
    {
        return None;
    }
    let clock = base_clock_mhz * aperf as f64 / mperf as f64;
    clock.is_finite().then_some(clock)
}

fn unsupported(identity: &CpuIdentity, reason: &str) -> io::Error {
    io::Error::new(
        io::ErrorKind::Unsupported,
        format!("Procesor {}: {reason}", identity.name),
    )
}
