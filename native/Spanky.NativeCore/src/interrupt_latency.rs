use windows::Win32::Foundation::{ERROR_NO_MORE_ITEMS, ERROR_SUCCESS};

use windows::Win32::System::Registry::{
    HKEY, HKEY_LOCAL_MACHINE, KEY_READ, REG_BINARY, REG_DWORD, REG_EXPAND_SZ, REG_QWORD, REG_SZ,
    REG_VALUE_TYPE, RegCloseKey, RegEnumKeyExW, RegOpenKeyExW, RegQueryValueExW,
};

use windows::core::{PCWSTR, PWSTR, w};


use crate::read_bounded_utf16_units;


const MAX_INSTANCE_ID_UNITS: usize = 512;

const MAX_MASK_BYTES: u32 = 4096;

const MAX_PCI_SCAN_INSTANCES: u32 = 1024;

const ENUM_PCI_ROOT: PCWSTR = w!(r"SYSTEM\CurrentControlSet\Enum\PCI");

const SUBKEY_MSI: PCWSTR =
    w!(r"Device Parameters\Interrupt Management\MessageSignaledInterruptProperties");

const SUBKEY_AFFINITY: PCWSTR = w!(r"Device Parameters\Interrupt Management\Affinity Policy");

const VAL_MSI_SUPPORTED: PCWSTR = w!("MSISupported");

const VAL_DEVICE_POLICY: PCWSTR = w!("DevicePolicy");

const VAL_ASSIGNMENT_OVERRIDE: PCWSTR = w!("AssignmentSetOverride");

#[repr(C)]
#[derive(Clone, Copy, Default, Debug, PartialEq, Eq)]
pub struct InterruptDeviceProbe {
    pub has_msi: u8,
    pub msi_supported: u8,
    pub has_device_policy: u8,
    pub has_explicit_mask: u8,
    pub device_policy: i32,
    pub mask_kind: i32,
    pub _reserved: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Default, Debug, PartialEq, Eq)]
pub struct PciInterruptSummary {
    pub pci_instances: u32,
    pub msi_enabled_count: u32,
    pub msi_disabled_count: u32,
    pub affinity_policy_count: u32,
    pub explicit_mask_count: u32,
}

struct RegKeyGuard(HKEY);

/// What one enumerated child key answered: a usable name, an entry to step
/// over, or the end of the level.
enum ChildOutcome {
    Name,
    Skip,
    End,
}

mod part1;
mod part2;

#[cfg(test)]
mod tests;
