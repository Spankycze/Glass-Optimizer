use super::*;
use super::part1::*;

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

/// Reads the child key name at `index` into `name`.
///
/// # Safety
/// `name` must be writable for its whole length and `parent` an open key.
pub(super) unsafe fn next_child_name(parent: HKEY, index: u32, name: &mut [u16]) -> ChildOutcome {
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
pub(super) fn count_instance(summary: &mut PciInterruptSummary, probe: &InterruptDeviceProbe) {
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
pub(super) unsafe fn scan_device_instances(dev_key: HKEY, summary: &mut PciInterruptSummary) -> bool {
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
pub(super) unsafe fn scan_pci_devices(pci_root: HKEY, summary: &mut PciInterruptSummary) -> bool {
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
