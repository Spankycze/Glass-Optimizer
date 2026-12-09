use std::io;
use std::marker::PhantomData;
use std::rc::Rc;
use std::sync::Mutex;
use std::time::Instant;

use core::arch::x86_64::{__cpuid, __cpuid_count};
use windows::Win32::Foundation::FILETIME;
use windows::Win32::System::SystemInformation::GROUP_AFFINITY;
use windows::Win32::System::Threading::{
    GetActiveProcessorCount, GetActiveProcessorGroupCount, GetCurrentThread, GetSystemTimes,
    SetThreadGroupAffinity,
};

use crate::intel_sensors::IntelSensors;
use crate::motherboard_sensors::MotherboardSensors;
use crate::pawnio::PawnIo;
use crate::sync::acquire_named_mutex_world;
use crate::telemetry::CpuTelemetrySample;

const MSR_PWR_UNIT: u32 = 0xC001_0299;
const MSR_PKG_ENERGY_STAT: u32 = 0xC001_029B;
const MSR_MPERF_RO: u32 = 0xC000_00E7;
const MSR_APERF_RO: u32 = 0xC000_00E8;
const SMN_TCON_CUR_TMP: u32 = 0x0005_9800;
const TEMP_RANGE_SEL_MASK: u32 = 0x0008_0000;
const TEMP_TJ_SEL_MASK: u32 = 0x0003_0000;
pub(crate) const MAX_COUNTER_DELTA: u64 = 20_000_000_000;

#[derive(Clone, Debug)]
pub(crate) struct CpuIdentity {
    pub(crate) name: String,
    pub(crate) vendor: String,
    pub(crate) family: u32,
    pub(crate) model: u32,
    pub(crate) processors: Vec<LogicalProcessor>,
    pub(crate) basic_leaf_max: u32,
    pub(crate) msr_supported: bool,
    pub(crate) thermal_features: u32,
    pub(crate) topology_reliable: bool,
}

#[derive(Clone, Copy, Debug)]
pub(crate) struct LogicalProcessor {
    pub(crate) group: u16,
    pub(crate) index: u32,
    pub(crate) node_id: u32,
    pub(crate) core_id: u32,
}

#[derive(Clone, Copy, Debug)]
pub(crate) struct Cpuid {
    pub(crate) eax: u32,
    pub(crate) ebx: u32,
    pub(crate) ecx: u32,
    pub(crate) edx: u32,
}

pub struct SensorBackend {
    identity: CpuIdentity,
    state: Mutex<SensorState>,
}

struct SensorState {
    cpu: CpuBackend,
    motherboard: MotherboardSensors,
    load: CpuLoadSampler,
}

enum CpuBackend {
    Amd(AmdFamily17),
    Intel(IntelSensors),
}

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

struct AmdFamily17 {
    pawn: PawnIo,
    power_processor: LogicalProcessor,
    last_power: Option<(Instant, u32)>,
    counters: Vec<Option<CounterSample>>,
}

#[derive(Clone, Copy)]
pub(crate) struct CounterSample {
    pub(crate) at: Instant,
    pub(crate) mperf: u64,
    pub(crate) aperf: u64,
}

impl AmdFamily17 {
    fn new(identity: &CpuIdentity) -> io::Result<Self> {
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

    fn read_msr(&self, index: u32) -> io::Result<u64> {
        let values = self
            .pawn
            .execute("ioctl_read_msr", &[i64::from(index)], 1)?;
        let value = values.first().copied().ok_or_else(|| {
            io::Error::new(io::ErrorKind::InvalidData, "PawnIO nevrátil hodnotu MSR")
        })?;
        Ok(value as u64)
    }

    fn read_temperature(&self) -> Option<f64> {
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

    fn read_effective_clock(&mut self, processors: &[LogicalProcessor]) -> Option<f64> {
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

    fn read_counter(&self, processor: LogicalProcessor) -> io::Result<CounterSample> {
        let _affinity = ThreadAffinity::set(processor.group, processor.index)?;
        let at = Instant::now();
        let mperf = self.read_msr(MSR_MPERF_RO)?;
        let aperf = self.read_msr(MSR_APERF_RO)?;
        Ok(CounterSample { at, mperf, aperf })
    }

    fn read_package_power(&mut self) -> Option<f64> {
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

fn effective_clock(previous: CounterSample, current: CounterSample) -> Option<f64> {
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

#[derive(Default)]
struct CpuLoadSampler {
    previous: Option<(u64, u64, u64)>,
}

impl CpuLoadSampler {
    fn sample(&mut self) -> Option<f64> {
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

fn filetime(value: FILETIME) -> u64 {
    (u64::from(value.dwHighDateTime) << 32) | u64::from(value.dwLowDateTime)
}

fn read_identity() -> io::Result<CpuIdentity> {
    let leaf0 = cpuid(0, 0);
    let vendor = cpuid_vendor(leaf0);
    let leaf1 = cpuid(1, 0);
    let base_family = (leaf1.eax >> 8) & 0x0F;
    let family = if base_family == 0x0F {
        ((leaf1.eax >> 20) & 0xFF) + base_family
    } else {
        base_family
    };
    let base_model = (leaf1.eax >> 4) & 0x0F;
    let model = if matches!(base_family, 0x06 | 0x0F) {
        ((leaf1.eax >> 16) & 0x0F) << 4 | base_model
    } else {
        base_model
    };
    let (processors, topology_reliable) = logical_processors(&vendor)?;
    if processors.is_empty() {
        return Err(io::Error::other(
            "Windows nevrátil žádný aktivní logický procesor",
        ));
    }
    let thermal_features = if leaf0.eax >= 6 { cpuid(6, 0).eax } else { 0 };
    let name = cpuid_brand_name().unwrap_or_else(|| {
        if vendor.is_empty() {
            format!("CPU rodiny {family}, model {model}")
        } else {
            format!("{vendor} rodiny {family}, model {model}")
        }
    });
    Ok(CpuIdentity {
        name,
        vendor,
        family,
        model,
        processors,
        basic_leaf_max: leaf0.eax,
        msr_supported: leaf1.edx & (1 << 5) != 0,
        thermal_features,
        topology_reliable,
    })
}

fn logical_processors(vendor: &str) -> io::Result<(Vec<LogicalProcessor>, bool)> {
    // SAFETY: API nepřijímá ukazatele a vrací počet aktivních processor skupin.
    let group_count = unsafe { GetActiveProcessorGroupCount() };
    if group_count == 0 {
        return Err(io::Error::last_os_error());
    }
    let mut processors = Vec::new();
    let mut topology_reliable = true;
    for group in 0..group_count {
        // SAFETY: Číslo skupiny pochází z platného rozsahu GetActiveProcessorGroupCount.
        let count = unsafe { GetActiveProcessorCount(group) };
        for index in 0..count {
            let _affinity = ThreadAffinity::set(group, index)?;
            let (processor, reliable) = if vendor == "AuthenticAMD" {
                let topology = cpuid(0x8000_001E, 0);
                (
                    LogicalProcessor {
                        group,
                        index,
                        node_id: topology.ecx & 0xFF,
                        core_id: topology.ebx & 0xFF,
                    },
                    true,
                )
            } else if vendor == "GenuineIntel" {
                intel_logical_processor(group, index)
            } else {
                (
                    LogicalProcessor {
                        group,
                        index,
                        node_id: 0,
                        core_id: cpuid(1, 0).ebx >> 24,
                    },
                    false,
                )
            };
            topology_reliable &= reliable;
            processors.push(processor);
        }
    }
    Ok((processors, topology_reliable))
}

fn intel_logical_processor(group: u16, index: u32) -> (LogicalProcessor, bool) {
    let basic_leaf_max = cpuid(0, 0).eax;
    let apic_id = cpuid(1, 0).ebx >> 24;
    if basic_leaf_max >= 0x1F {
        for subleaf in 0..16 {
            let leaf = cpuid(0x1F, subleaf);
            match (leaf.ebx >> 24) & 0xFF {
                0 => break,
                1 => {}
                2 => {
                    let package_shift = leaf.eax & 0x1F;
                    if package_shift < 32 {
                        return (
                            LogicalProcessor {
                                group,
                                index,
                                node_id: leaf.edx >> package_shift,
                                core_id: leaf.edx,
                            },
                            true,
                        );
                    }
                }
                _ => {}
            }
        }
    }
    if basic_leaf_max >= 0x0B {
        let mut core_id = None;
        for subleaf in 0..8 {
            let leaf = cpuid(0x0B, subleaf);
            let level_type = leaf.ebx & 0xFF;
            if level_type == 0 {
                break;
            }
            if level_type == 1 {
                core_id = Some(leaf.edx);
            } else if level_type == 2 {
                if let Some(core_id) = core_id {
                    return (
                        LogicalProcessor {
                            group,
                            index,
                            node_id: leaf.edx,
                            core_id,
                        },
                        true,
                    );
                }
            }
        }
    }
    (
        LogicalProcessor {
            group,
            index,
            node_id: 0,
            core_id: apic_id,
        },
        false,
    )
}

fn cpuid_vendor(leaf: Cpuid) -> String {
    let mut bytes = Vec::with_capacity(12);
    for value in [leaf.ebx, leaf.edx, leaf.ecx] {
        bytes.extend_from_slice(&value.to_le_bytes());
    }
    String::from_utf8_lossy(&bytes).trim().to_string()
}

fn cpuid_brand_name() -> Option<String> {
    let maximum = __cpuid(0x8000_0000).eax;
    if maximum < 0x8000_0004 {
        return None;
    }
    let mut bytes = Vec::with_capacity(48);
    for leaf in 0x8000_0002..=0x8000_0004 {
        let value = __cpuid(leaf);
        for register in [value.eax, value.ebx, value.ecx, value.edx] {
            bytes.extend_from_slice(&register.to_le_bytes());
        }
    }
    let name = String::from_utf8_lossy(&bytes)
        .trim_matches('\0')
        .trim()
        .to_string();
    (!name.is_empty()).then_some(name)
}

pub(crate) fn cpuid(leaf: u32, subleaf: u32) -> Cpuid {
    let value = __cpuid_count(leaf, subleaf);
    Cpuid {
        eax: value.eax,
        ebx: value.ebx,
        ecx: value.ecx,
        edx: value.edx,
    }
}

pub(crate) struct ThreadAffinity {
    previous: GROUP_AFFINITY,
    _thread_affine: PhantomData<Rc<()>>,
}

impl ThreadAffinity {
    pub(crate) fn set(group: u16, index: u32) -> io::Result<Self> {
        if index >= 64 {
            return Err(io::Error::new(
                io::ErrorKind::InvalidInput,
                "Index logického procesoru překračuje 64bitovou masku",
            ));
        }
        let affinity = GROUP_AFFINITY {
            Group: group,
            Mask: 1_usize << index,
            Reserved: [0; 3],
        };
        let mut previous = GROUP_AFFINITY::default();
        // SAFETY: Ukazatele směřují na platné struktury; pseudo-handle identifikuje aktuální vlákno.
        let result =
            unsafe { SetThreadGroupAffinity(GetCurrentThread(), &affinity, Some(&mut previous)) };
        if !result.as_bool() {
            return Err(io::Error::last_os_error());
        }
        Ok(Self {
            previous,
            _thread_affine: PhantomData,
        })
    }
}

impl Drop for ThreadAffinity {
    fn drop(&mut self) {
        // SAFETY: Předchozí affinitu vrátil SetThreadGroupAffinity pro stejné vlákno.
        let _ = unsafe { SetThreadGroupAffinity(GetCurrentThread(), &self.previous, None) };
    }
}
