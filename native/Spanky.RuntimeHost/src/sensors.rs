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

#[derive(Default)]
struct CpuLoadSampler {
    previous: Option<(u64, u64, u64)>,
}

pub(crate) struct ThreadAffinity {
    previous: GROUP_AFFINITY,
    _thread_affine: PhantomData<Rc<()>>,
}

mod part1;
mod part2;

#[allow(unused_imports)]
pub(crate) use part1::{average_core_clocks, push_core_clock};
#[allow(unused_imports)]
pub(crate) use part2::{cpuid};
