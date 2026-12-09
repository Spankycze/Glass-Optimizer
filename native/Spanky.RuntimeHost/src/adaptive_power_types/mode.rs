use std::fmt;
use std::io;

/// Stabilní stavové třídy adaptive power runtime.
#[derive(Clone, Copy, Debug, Default, Eq, PartialEq)]
pub(crate) enum RuntimeMode {
    #[default]
    Unknown,
    Idle,
    Balanced,
    Performance,
}

impl RuntimeMode {
    pub(crate) fn from_ordinal(value: i32) -> Option<Self> {
        match value {
            0 => Some(Self::Unknown),
            1 => Some(Self::Idle),
            2 => Some(Self::Balanced),
            3 => Some(Self::Performance),
            _ => None,
        }
    }

    pub(crate) const fn ordinal(self) -> i32 {
        match self {
            Self::Unknown => 0,
            Self::Idle => 1,
            Self::Balanced => 2,
            Self::Performance => 3,
        }
    }

    pub(crate) const fn name(self) -> &'static str {
        match self {
            Self::Unknown => "Unknown",
            Self::Idle => "Idle",
            Self::Balanced => "Balanced",
            Self::Performance => "Performance",
        }
    }
}

/// Windows GUID v přesném C ABI rozložení; bez další závislosti.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
#[repr(C)]
pub(crate) struct PowerGuid {
    pub data1: u32,
    pub data2: u16,
    pub data3: u16,
    pub data4: [u8; 8],
}

impl PowerGuid {
    pub(crate) fn parse(value: &str) -> io::Result<Self> {
        let hex = |text: &str| -> io::Result<u32> {
            u32::from_str_radix(text, 16)
                .map_err(|_| io::Error::new(io::ErrorKind::InvalidData, "Neplatné power GUID"))
        };
        if value.len() != 36
            || value.as_bytes().get(8) != Some(&b'-')
            || value.as_bytes().get(13) != Some(&b'-')
            || value.as_bytes().get(18) != Some(&b'-')
            || value.as_bytes().get(23) != Some(&b'-')
        {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "Neplatné power GUID",
            ));
        }
        let byte = |range: std::ops::Range<usize>| -> io::Result<u8> {
            let text = value
                .get(range)
                .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidData, "Neplatné power GUID"))?;
            u8::from_str_radix(text, 16)
                .map_err(|_| io::Error::new(io::ErrorKind::InvalidData, "Neplatné power GUID"))
        };
        let data1 = value
            .get(0..8)
            .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidData, "Neplatné power GUID"))?;
        let data2 = value
            .get(9..13)
            .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidData, "Neplatné power GUID"))?;
        let data3 = value
            .get(14..18)
            .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidData, "Neplatné power GUID"))?;
        Ok(Self {
            data1: hex(data1)?,
            data2: hex(data2)? as u16,
            data3: hex(data3)? as u16,
            data4: [
                byte(19..21)?,
                byte(21..23)?,
                byte(24..26)?,
                byte(26..28)?,
                byte(28..30)?,
                byte(30..32)?,
                byte(32..34)?,
                byte(34..36)?,
            ],
        })
    }
}

impl fmt::Display for PowerGuid {
    fn fmt(&self, formatter: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(
            formatter,
            "{:08x}-{:04x}-{:04x}-{:02x}{:02x}-{:02x}{:02x}{:02x}{:02x}{:02x}{:02x}",
            self.data1,
            self.data2,
            self.data3,
            self.data4[0],
            self.data4[1],
            self.data4[2],
            self.data4[3],
            self.data4[4],
            self.data4[5],
            self.data4[6],
            self.data4[7]
        )
    }
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub(crate) struct PowerModeInput {
    pub load: f64,
    pub raw_load: f64,
    pub package_power: f64,
    pub clock: f64,
    pub predicted_temperature: f64,
    pub confidence: f64,
    pub anomaly: f64,
    pub last_idle_exit_ticks: i64,
    pub last_transition_ticks: i64,
    pub now_ticks: i64,
    pub workload: i32,
    pub mode: i32,
    pub game_active: u8,
    pub real_idle: u8,
    pub user_input_idle: u8,
    pub smart_enabled: u8,
    pub prefer_idle: u8,
    pub package_power_present: u8,
    pub last_idle_exit_kind: u8,
    pub last_transition_kind: u8,
    pub now_kind: u8,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub(crate) struct PowerModeState {
    pub performance_votes: i32,
    pub idle_votes: i32,
    pub exit_votes: i32,
    pub thermal_votes: i32,
    pub deferred_transitions: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub(crate) struct WorkloadStabilizerSnapshot {
    pub stable: i32,
    pub candidate: i32,
    pub votes: i32,
    pub last_observed_cpu_sample_ticks: i64,
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub(crate) struct PerformanceSample {
    pub ticks: i64,
    pub cpu: f64,
    pub memory: f64,
    pub delay: f64,
    pub fixed_work: f64,
    pub foreground: f64,
    pub temperature: f64,
    pub workload: *const u16,
    pub workload_len: u32,
    pub valid: u8,
    pub temperature_present: u8,
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub(crate) struct EppApproval {
    pub plan: *const u16,
    pub current_plan: *const u16,
    pub cpu: *const u16,
    pub plan_len: i32,
    pub current_plan_len: i32,
    pub cpu_len: i32,
    pub epp: i32,
    pub build: i32,
    pub current_build: i32,
    pub checked: i64,
    pub now: i64,
}

const _: () = assert!(std::mem::size_of::<PowerModeInput>() == 104);
const _: () = assert!(std::mem::align_of::<PowerModeInput>() == 8);
const _: () = assert!(std::mem::size_of::<PowerModeState>() == 20);
const _: () = assert!(std::mem::size_of::<WorkloadStabilizerSnapshot>() == 24);
const _: () = assert!(std::mem::size_of::<PerformanceSample>() == 72);
const _: () = assert!(std::mem::size_of::<EppApproval>() == 64);
const _: () = assert!(std::mem::size_of::<PowerGuid>() == 16);
