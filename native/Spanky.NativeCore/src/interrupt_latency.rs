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

impl RegKeyGuard {
    fn open_read(parent: HKEY, subkey: PCWSTR) -> Option<Self> {
        let mut handle = HKEY::default();
        // SAFETY: `subkey` is NUL-terminated UTF-16 and `handle` is writable out storage.
        let status = unsafe { RegOpenKeyExW(parent, subkey, Some(0), KEY_READ, &mut handle) };
        if status == ERROR_SUCCESS {
            Some(Self(handle))
        } else {
            None
        }
    }

    fn raw(&self) -> HKEY {
        self.0
    }
}

impl Drop for RegKeyGuard {
    fn drop(&mut self) {
        if !self.0.is_invalid() {
            // SAFETY: Exclusively owns this HKEY and closes it once.
            unsafe {
                let _ = RegCloseKey(self.0);
            }
        }
    }
}

fn read_dword(key: HKEY, name: PCWSTR) -> Option<i32> {
    let mut value = 0u32;
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = std::mem::size_of::<u32>() as u32;
    // SAFETY: `value` is 4-byte aligned writable storage matching `bytes`.
    let status = unsafe {
        RegQueryValueExW(
            key,
            name,
            None,
            Some(&mut kind),
            Some((&mut value as *mut u32).cast::<u8>()),
            Some(&mut bytes),
        )
    };
    if status == ERROR_SUCCESS && kind == REG_DWORD && bytes == std::mem::size_of::<u32>() as u32 {
        Some(value as i32)
    } else {
        None
    }
}

fn format_binary_mask_hex(bytes: &[u8]) -> String {
    const HEX: &[u8; 16] = b"0123456789ABCDEF";
    let mut out = String::with_capacity(2 + bytes.len() * 2);
    out.push_str("0x");
    for &b in bytes.iter().rev() {
        out.push(HEX[(b >> 4) as usize] as char);
        out.push(HEX[(b & 0x0F) as usize] as char);
    }
    out
}

/// Reads the type and stored size of the affinity override, refusing the sizes
/// no caller could interpret.
fn query_mask_shape(key: HKEY) -> Option<(REG_VALUE_TYPE, u32)> {
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = 0u32;
    // SAFETY: Querying value type and byte length with null data pointer.
    let status = unsafe {
        RegQueryValueExW(
            key,
            VAL_ASSIGNMENT_OVERRIDE,
            None,
            Some(&mut kind),
            None,
            Some(&mut bytes),
        )
    };
    if status != ERROR_SUCCESS || !mask_shape_is_usable(bytes) {
        return None;
    }
    Some((kind, bytes))
}

fn mask_shape_is_usable(bytes: u32) -> bool {
    bytes != 0 && bytes <= MAX_MASK_BYTES
}

fn binary_mask_text(data: &[u8], read_bytes: u32) -> Option<String> {
    let filled = (read_bytes as usize).min(data.len());
    if filled == 0 {
        return None;
    }
    Some(format_binary_mask_hex(&data[..filled]))
}

fn text_mask_text(units: &[u16], read_bytes: u32) -> Option<String> {
    let filled = (read_bytes as usize / 2).min(units.len());
    let len = units[..filled]
        .iter()
        .position(|&unit| unit == 0)
        .unwrap_or(filled);
    let text = String::from_utf16_lossy(&units[..len]);
    if text.trim().is_empty() {
        return None;
    }
    Some(text)
}

fn read_binary_mask(key: HKEY, bytes: u32) -> Option<(i32, String)> {
    let mut kind = REG_VALUE_TYPE::default();
    let mut data = vec![0u8; bytes as usize];
    let mut read_bytes = bytes;
    // SAFETY: `data` has length `read_bytes`.
    let status = unsafe {
        RegQueryValueExW(
            key,
            VAL_ASSIGNMENT_OVERRIDE,
            None,
            Some(&mut kind),
            Some(data.as_mut_ptr()),
            Some(&mut read_bytes),
        )
    };
    if status != ERROR_SUCCESS || kind != REG_BINARY {
        return None;
    }
    binary_mask_text(&data, read_bytes).map(|text| (1, text))
}

fn read_text_mask(key: HKEY, bytes: u32) -> Option<(i32, String)> {
    let unit_count = (bytes as usize).div_ceil(2);
    let mut units = vec![0u16; unit_count];
    let mut kind = REG_VALUE_TYPE::default();
    let mut read_bytes = (unit_count * 2) as u32;
    // SAFETY: `units` is naturally aligned `Vec<u16>` matching `read_bytes`.
    let status = unsafe {
        RegQueryValueExW(
            key,
            VAL_ASSIGNMENT_OVERRIDE,
            None,
            Some(&mut kind),
            Some(units.as_mut_ptr().cast::<u8>()),
            Some(&mut read_bytes),
        )
    };
    if status != ERROR_SUCCESS || !is_text_value_kind(kind) {
        return None;
    }
    text_mask_text(&units, read_bytes).map(|text| (2, text))
}

fn is_text_value_kind(kind: REG_VALUE_TYPE) -> bool {
    kind == REG_SZ || kind == REG_EXPAND_SZ
}

fn read_qword_mask(key: HKEY) -> Option<(i32, String)> {
    let mut kind = REG_VALUE_TYPE::default();
    let mut value = 0u64;
    let mut read_bytes = 8u32;
    // SAFETY: `value` is 8-byte aligned writable storage matching `read_bytes`.
    let status = unsafe {
        RegQueryValueExW(
            key,
            VAL_ASSIGNMENT_OVERRIDE,
            None,
            Some(&mut kind),
            Some((&mut value as *mut u64).cast::<u8>()),
            Some(&mut read_bytes),
        )
    };
    if status != ERROR_SUCCESS || kind != REG_QWORD || read_bytes != 8 {
        return None;
    }
    Some((2, value.to_string()))
}

fn read_assignment_mask(key: HKEY) -> Option<(i32, String)> {
    let (kind, bytes) = query_mask_shape(key)?;
    match kind {
        REG_BINARY => read_binary_mask(key, bytes),
        REG_SZ | REG_EXPAND_SZ => read_text_mask(key, bytes),
        REG_DWORD if bytes == 4 => {
            read_dword(key, VAL_ASSIGNMENT_OVERRIDE).map(|value| (2, value.to_string()))
        }
        REG_QWORD if bytes == 8 => read_qword_mask(key),
        _ => None,
    }
}

fn build_wide_subkey(prefix: &str, middle_units: &[u16], suffix: &str) -> Vec<u16> {
    let mut wide = Vec::with_capacity(prefix.len() + middle_units.len() + suffix.len() + 1);
    wide.extend(prefix.encode_utf16());
    wide.extend_from_slice(middle_units);
    wide.extend(suffix.encode_utf16());
    wide.push(0);
    wide
}

fn probe_instance_keys(instance_key: HKEY) -> (InterruptDeviceProbe, String) {
    let mut probe = InterruptDeviceProbe::default();
    let mut mask_text = String::new();

    if let Some(msi_key) = RegKeyGuard::open_read(instance_key, SUBKEY_MSI) {
        if let Some(msi_val) = read_dword(msi_key.raw(), VAL_MSI_SUPPORTED) {
            probe.has_msi = 1;
            probe.msi_supported = u8::from(msi_val != 0);
        }
    }

    if let Some(aff_key) = RegKeyGuard::open_read(instance_key, SUBKEY_AFFINITY) {
        if let Some(policy) = read_dword(aff_key.raw(), VAL_DEVICE_POLICY) {
            probe.has_device_policy = 1;
            probe.device_policy = policy;
        }
        if let Some((mask_kind, text)) = read_assignment_mask(aff_key.raw()) {
            probe.has_explicit_mask = 1;
            probe.mask_kind = mask_kind;
            mask_text = text;
        }
    }

    (probe, mask_text)
}

#[inline]
unsafe fn write_out_usize(out: *mut usize, value: usize) {
    if !out.is_null() {
        *out = value;
    }
}

/// Probes both `MessageSignaledInterruptProperties` (`MSISupported`) and `Affinity Policy`
/// (`DevicePolicy`, `AssignmentSetOverride`) for a single device `instance_id` under
/// `HKLM\SYSTEM\CurrentControlSet\Enum\<instance_id>` in one FFI call.
/// Returns `1` on completion, `-1` on invalid arguments.
///
/// # Safety
/// `instance_id` must be a valid NUL-terminated UTF-16 string; `out_probe` must be writable;
/// `mask_text_utf8` may be null only if `mask_text_capacity == 0`.
#[no_mangle]
pub unsafe extern "C" fn spanky_interrupt_probe_device(
    instance_id: *const u16,
    out_probe: *mut InterruptDeviceProbe,
    mask_text_utf8: *mut u8,
    mask_text_capacity: usize,
    out_mask_text_len: *mut usize,
) -> i32 {
    std::panic::catch_unwind(|| {
        write_out_usize(out_mask_text_len, 0);
        if out_probe.is_null() || (mask_text_utf8.is_null() && mask_text_capacity > 0) {
            return -1;
        }
        *out_probe = InterruptDeviceProbe::default();

        let Some(id_units) = read_bounded_utf16_units(instance_id, MAX_INSTANCE_ID_UNITS) else {
            return -1;
        };
        if id_units.is_empty() {
            return -1;
        }

        let instance_subkey = build_wide_subkey(r"SYSTEM\CurrentControlSet\Enum\", &id_units, "");
        let Some(instance_key) =
            RegKeyGuard::open_read(HKEY_LOCAL_MACHINE, PCWSTR(instance_subkey.as_ptr()))
        else {
            return 1;
        };

        let (probe, mask_text) = probe_instance_keys(instance_key.raw());
        *out_probe = probe;

        let bytes = mask_text.as_bytes();
        write_out_usize(out_mask_text_len, bytes.len());
        if !mask_text_utf8.is_null() && mask_text_capacity > 0 && !bytes.is_empty() {
            let to_copy = bytes.len().min(mask_text_capacity);
            std::ptr::copy_nonoverlapping(bytes.as_ptr(), mask_text_utf8, to_copy);
        }

        1
    })
    .unwrap_or(-1)
}

/// Performs a bounded read-only scan of `HKLM\SYSTEM\CurrentControlSet\Enum\PCI`
/// summarizing MSI-X and Affinity Policy registry states across PCI device instances.
/// Returns `1` on success, `0` if PCI enum root is unavailable, `-1` on invalid arguments.
///
/// # Safety
/// `out_summary` must be a valid writable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_interrupt_scan_pci_summary(
    out_summary: *mut PciInterruptSummary,
) -> i32 {
    std::panic::catch_unwind(|| {
        if out_summary.is_null() {
            return -1;
        }
        *out_summary = PciInterruptSummary::default();

        let Some(pci_root) = RegKeyGuard::open_read(HKEY_LOCAL_MACHINE, ENUM_PCI_ROOT) else {
            return 0;
        };

        let mut summary = PciInterruptSummary::default();
        scan_pci_devices(pci_root.raw(), &mut summary);
        *out_summary = summary;
        1
    })
    .unwrap_or(-1)
}

/// What one enumerated child key answered: a usable name, an entry to step
/// over, or the end of the level.
enum ChildOutcome {
    Name,
    Skip,
    End,
}

/// Reads the child key name at `index` into `name`.
///
/// # Safety
/// `name` must be writable for its whole length and `parent` an open key.
unsafe fn next_child_name(parent: HKEY, index: u32, name: &mut [u16]) -> ChildOutcome {
    let mut len = name.len() as u32;
    let status = RegEnumKeyExW(
        parent,
        index,
        Some(PWSTR(name.as_mut_ptr())),
        &mut len,
        None,
        None,
        None,
        None,
    );
    if status == ERROR_NO_MORE_ITEMS {
        return ChildOutcome::End;
    }
    if status != ERROR_SUCCESS || len == 0 || len as usize >= name.len() {
        return ChildOutcome::Skip;
    }
    ChildOutcome::Name
}

/// Folds one instance's probe into the scan totals.
fn count_instance(summary: &mut PciInterruptSummary, probe: &InterruptDeviceProbe) {
    summary.pci_instances = summary.pci_instances.saturating_add(1);
    if probe.has_msi != 0 {
        let counter = if probe.msi_supported != 0 {
            &mut summary.msi_enabled_count
        } else {
            &mut summary.msi_disabled_count
        };
        *counter = counter.saturating_add(1);
    }
    if probe.has_device_policy != 0 {
        summary.affinity_policy_count = summary.affinity_policy_count.saturating_add(1);
    }
    if probe.has_explicit_mask != 0 {
        summary.explicit_mask_count = summary.explicit_mask_count.saturating_add(1);
    }
}

/// Counts the instances of one device, answering whether the scan cap stopped it.
///
/// # Safety
/// `dev_key` must be an open key.
unsafe fn scan_device_instances(dev_key: HKEY, summary: &mut PciInterruptSummary) -> bool {
    let mut inst_name = [0u16; 256];
    let mut inst_idx = 0u32;
    loop {
        if summary.pci_instances >= MAX_PCI_SCAN_INSTANCES {
            return true;
        }
        match next_child_name(dev_key, inst_idx, &mut inst_name) {
            ChildOutcome::End => return false,
            ChildOutcome::Skip => {}
            ChildOutcome::Name => {
                if let Some(inst_key) = RegKeyGuard::open_read(dev_key, PCWSTR(inst_name.as_ptr()))
                {
                    let (probe, _) = probe_instance_keys(inst_key.raw());
                    count_instance(summary, &probe);
                }
            }
        }
        inst_idx = inst_idx.saturating_add(1);
    }
}

/// Walks the PCI enum level, answering whether the scan cap stopped it.
///
/// # Safety
/// `pci_root` must be the open `Enum\PCI` key.
unsafe fn scan_pci_devices(pci_root: HKEY, summary: &mut PciInterruptSummary) -> bool {
    let mut dev_name = [0u16; 256];
    let mut dev_idx = 0u32;
    loop {
        match next_child_name(pci_root, dev_idx, &mut dev_name) {
            ChildOutcome::End => return false,
            ChildOutcome::Skip => {}
            ChildOutcome::Name => {
                if let Some(dev_key) = RegKeyGuard::open_read(pci_root, PCWSTR(dev_name.as_ptr())) {
                    if scan_device_instances(dev_key.raw(), summary) {
                        return true;
                    }
                }
            }
        }
        dev_idx = dev_idx.saturating_add(1);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn struct_layouts_and_hex_mask_formatting_are_stable() {
        assert_eq!(std::mem::size_of::<InterruptDeviceProbe>(), 16);
        assert_eq!(std::mem::size_of::<PciInterruptSummary>(), 20);
        assert_eq!(format_binary_mask_hex(&[0x0F]), "0x0F");
        assert_eq!(
            format_binary_mask_hex(&[0x01, 0x00, 0xAA, 0xFF]),
            "0xFFAA0001"
        );
    }

    #[test]
    fn exports_reject_null_and_invalid_arguments() {
        let mut probe = InterruptDeviceProbe::default();
        let mut len = 99usize;
        let id: Vec<u16> = r"PCI\VEN_0000&DEV_0000\0"
            .encode_utf16()
            .chain(std::iter::once(0))
            .collect();

        assert_eq!(
            unsafe {
                spanky_interrupt_probe_device(
                    std::ptr::null(),
                    &mut probe,
                    std::ptr::null_mut(),
                    0,
                    &mut len,
                )
            },
            -1
        );
        assert_eq!(
            unsafe {
                spanky_interrupt_probe_device(
                    id.as_ptr(),
                    std::ptr::null_mut(),
                    std::ptr::null_mut(),
                    0,
                    &mut len,
                )
            },
            -1
        );
        assert_eq!(
            unsafe {
                spanky_interrupt_probe_device(
                    id.as_ptr(),
                    &mut probe,
                    std::ptr::null_mut(),
                    16,
                    &mut len,
                )
            },
            -1
        );
        assert_eq!(
            unsafe { spanky_interrupt_scan_pci_summary(std::ptr::null_mut()) },
            -1
        );
    }

    #[test]
    fn live_read_only_pci_summary_succeeds() {
        let mut summary = PciInterruptSummary::default();
        let rc = unsafe { spanky_interrupt_scan_pci_summary(&mut summary) };
        assert_eq!(rc, 1);
        assert!(summary.pci_instances <= MAX_PCI_SCAN_INSTANCES);
    }

    #[test]
    fn counting_an_instance_maps_a_supported_msi_to_the_enabled_counter() {
        let mut summary = PciInterruptSummary::default();
        let probe = InterruptDeviceProbe {
            has_msi: 1,
            msi_supported: 1,
            has_device_policy: 1,
            has_explicit_mask: 1,
            ..Default::default()
        };
        count_instance(&mut summary, &probe);
        assert_eq!(summary.pci_instances, 1);
        assert_eq!(summary.msi_enabled_count, 1);
        assert_eq!(summary.msi_disabled_count, 0);
        assert_eq!(summary.affinity_policy_count, 1);
        assert_eq!(summary.explicit_mask_count, 1);
    }

    #[test]
    fn an_unsupported_msi_counts_as_disabled_and_a_silent_probe_counts_nothing_else() {
        let mut summary = PciInterruptSummary::default();
        let disabled = InterruptDeviceProbe {
            has_msi: 1,
            msi_supported: 0,
            ..Default::default()
        };
        count_instance(&mut summary, &disabled);
        assert_eq!(summary.msi_disabled_count, 1);
        assert_eq!(summary.msi_enabled_count, 0);
        assert_eq!(summary.affinity_policy_count, 0);
        assert_eq!(summary.explicit_mask_count, 0);

        count_instance(&mut summary, &InterruptDeviceProbe::default());
        assert_eq!(summary.pci_instances, 2);
        assert_eq!(summary.msi_disabled_count, 1);
    }

    #[test]
    fn the_instance_counters_saturate_instead_of_overflowing() {
        let mut summary = PciInterruptSummary {
            pci_instances: u32::MAX,
            ..Default::default()
        };
        count_instance(&mut summary, &InterruptDeviceProbe::default());
        assert_eq!(summary.pci_instances, u32::MAX);
    }

    #[test]
    fn the_mask_shape_guard_accepts_only_a_usable_stored_size() {
        assert!(!mask_shape_is_usable(0));
        assert!(mask_shape_is_usable(1));
        assert!(mask_shape_is_usable(MAX_MASK_BYTES));
        assert!(!mask_shape_is_usable(MAX_MASK_BYTES + 1));
    }

    #[test]
    fn a_binary_mask_reports_the_bytes_actually_read() {
        assert_eq!(
            binary_mask_text(&[0xAA, 0xBB], 2),
            Some("0xBBAA".to_string())
        );
        assert_eq!(binary_mask_text(&[0xAA, 0xBB], 1), Some("0xAA".to_string()));
        assert_eq!(
            binary_mask_text(&[0xAA, 0xBB], 9),
            Some("0xBBAA".to_string())
        );
        assert_eq!(binary_mask_text(&[0xAA], 0), None);
    }

    #[test]
    fn a_text_mask_stops_at_the_terminator_and_ignores_a_blank_value() {
        let units: Vec<u16> = "0-3".encode_utf16().collect();
        assert_eq!(
            text_mask_text(&units, (units.len() * 2) as u32),
            Some("0-3".to_string())
        );
        let terminated: Vec<u16> = "0-3\0zz".encode_utf16().collect();
        assert_eq!(
            text_mask_text(&terminated, (terminated.len() * 2) as u32),
            Some("0-3".to_string())
        );
        let blank: Vec<u16> = "   ".encode_utf16().collect();
        assert_eq!(text_mask_text(&blank, (blank.len() * 2) as u32), None);
        assert_eq!(text_mask_text(&[], 0), None);
    }

    #[test]
    fn a_key_without_the_override_has_no_mask() {
        let Some(key) = RegKeyGuard::open_read(HKEY_LOCAL_MACHINE, w!("SOFTWARE")) else {
            return;
        };
        assert_eq!(read_assignment_mask(key.raw()), None);
    }
}
