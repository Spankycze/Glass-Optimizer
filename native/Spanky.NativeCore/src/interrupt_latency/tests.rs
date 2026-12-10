use super::part1::*;
use super::part2::*;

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
