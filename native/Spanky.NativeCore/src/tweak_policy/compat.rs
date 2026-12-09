//! Static and hardware compatibility checks.

use super::codes::*;
use super::text::*;

pub(crate) fn check_static_compat(
    tweak_id: &[u16],
    min_windows_build: i32,
    current_build: i32,
    ps_mm_agent: bool,
) -> i32 {
    if current_build < min_windows_build {
        return COMPAT_STATIC_BUILD_TOO_LOW;
    }
    if equals_ascii_ignore_case(tweak_id, "mem.compression") && !ps_mm_agent {
        return COMPAT_STATIC_MISSING_PS_MMAGENT;
    }
    COMPAT_STATIC_SUPPORTED
}

/// What a scope name asks about.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(super) enum HardwareScope {
    AnyGpu,
    Nvidia,
    Amd,
    Intel,
    /// A flag that must be present in `hw_flags`.
    Flag(u32),
    /// A name no rule claims; such a scope never blocks.
    Unknown,
}

impl HardwareScope {
    fn is_gpu(self) -> bool {
        matches!(self, Self::AnyGpu | Self::Nvidia | Self::Amd | Self::Intel)
    }
}

const NVIDIA_VENDOR_NAMES: [&str; 1] = ["nvidia"];
const AMD_VENDOR_NAMES: [&str; 2] = ["amd", "advanced micro devices"];
const INTEL_VENDOR_NAMES: [&str; 1] = ["intel"];

pub(super) fn hardware_scope(scope: &[u16]) -> HardwareScope {
    let named = |alias: &str, canonical: &str| {
        equals_ascii_ignore_case(scope, alias) || equals_ascii_ignore_case(scope, canonical)
    };
    if named("gpu", "gpu:any") {
        return HardwareScope::AnyGpu;
    }
    if named("nvidia", "gpu:nvidia") {
        return HardwareScope::Nvidia;
    }
    if named("amd", "gpu:amd") {
        return HardwareScope::Amd;
    }
    if named("intel", "gpu:intel") {
        return HardwareScope::Intel;
    }
    let flags: [(&str, u32); 5] = [
        ("bluetooth", HW_FLAG_BLUETOOTH),
        ("optical", HW_FLAG_OPTICAL),
        ("serial", HW_FLAG_SERIAL),
        ("floppy", HW_FLAG_FLOPPY),
        ("network", HW_FLAG_NETWORK),
    ];
    for (name, flag) in flags {
        if equals_ascii_ignore_case(scope, name) {
            return HardwareScope::Flag(flag);
        }
    }
    HardwareScope::Unknown
}

pub(super) fn gpu_vendor_matches(vendor: &[u16], names: &[&str]) -> bool {
    names
        .iter()
        .any(|name| contains_ascii_ignore_case(vendor, name))
}

pub(crate) fn check_hardware_scope(
    scope_units: &[u16],
    gpu_vendor_units: &[u16],
    has_gpu: bool,
    hw_flags: u32,
) -> Option<i32> {
    if scope_units.iter().any(|&u| u >= 0x0080) {
        return None;
    }
    let scope = trim_ascii(scope_units);
    let kind = hardware_scope(scope);
    let supported = match kind {
        HardwareScope::AnyGpu => has_gpu,
        HardwareScope::Nvidia => gpu_vendor_matches(gpu_vendor_units, &NVIDIA_VENDOR_NAMES),
        HardwareScope::Amd => gpu_vendor_matches(gpu_vendor_units, &AMD_VENDOR_NAMES),
        HardwareScope::Intel => gpu_vendor_matches(gpu_vendor_units, &INTEL_VENDOR_NAMES),
        HardwareScope::Flag(flag) => hw_flags & flag != 0,
        HardwareScope::Unknown => true,
    };
    if supported {
        return Some(COMPAT_HW_SUPPORTED);
    }
    let gpu_scope = kind.is_gpu() || starts_with_ascii_ignore_case(scope, "gpu:");
    Some(if gpu_scope {
        COMPAT_HW_GPU_MISMATCH
    } else {
        COMPAT_HW_SCOPE_NOT_FOUND
    })
}
