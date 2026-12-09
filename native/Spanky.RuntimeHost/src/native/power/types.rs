//! AI workload class and CPU-load source shared by the power wrappers.

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub(crate) enum AiCpuLoadSource {
    Unknown,
    Hardware,
    NativeProcesses,
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
#[repr(i32)]
pub enum AiWorkloadClass {
    Unknown = 0,
    Idle = 1,
    Background = 2,
    Interactive = 3,
    Game = 4,
}

impl AiWorkloadClass {
    pub(crate) const fn ordinal(self) -> i32 {
        self as i32
    }

    pub(crate) fn from_ordinal(value: i32) -> Option<Self> {
        match value {
            0 => Some(Self::Unknown),
            1 => Some(Self::Idle),
            2 => Some(Self::Background),
            3 => Some(Self::Interactive),
            4 => Some(Self::Game),
            _ => None,
        }
    }

    pub(crate) const fn name(self) -> &'static str {
        match self {
            Self::Unknown => "Unknown",
            Self::Idle => "Idle",
            Self::Background => "Background",
            Self::Interactive => "Interactive",
            Self::Game => "Game",
        }
    }
}

pub(super) const fn source_code(source: AiCpuLoadSource) -> u8 {
    match source {
        AiCpuLoadSource::Unknown => 0,
        AiCpuLoadSource::Hardware => 1,
        AiCpuLoadSource::NativeProcesses => 2,
    }
}
