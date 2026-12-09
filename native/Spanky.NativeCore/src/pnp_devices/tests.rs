use super::bluetooth::{is_allowed_intel_bluetooth_id, spanky_set_intel_bluetooth_device_state};
use super::disconnected::spanky_remove_disconnected_usb_hid_device;
use super::exports::{spanky_get_device_inventory_utf8, spanky_get_disconnected_devices_utf8};
use super::present::is_usb_hid_candidate;
use crate::{clean_field, write_text_size_query};

/// A NUL-terminated UTF-16 argument exactly as the FFI layer receives it.
fn nul(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

#[test]
fn a_usb_or_hid_candidate_needs_one_matching_field() {
    // The walk is a superset for the managed `OrdinalIgnoreCase` rule, so every
    // field that rule reads must be able to admit a device on its own.
    assert!(is_usb_hid_candidate("USB\\VID_046D&PID_C52B\\5&1", "", ""));
    assert!(is_usb_hid_candidate("hid\\vid_046d&PID_C52B\\5&1", "", ""));
    assert!(is_usb_hid_candidate("PCI\\VEN_8086", "USB", ""));
    assert!(is_usb_hid_candidate("PCI\\VEN_8086", "hidclass", ""));
    assert!(is_usb_hid_candidate("ACPI\\PNP0303", "Keyboard", ""));
    assert!(is_usb_hid_candidate("ACPI\\PNP0F13", "Mouse", ""));
    assert!(is_usb_hid_candidate("BTHENUM\\{0000}", "", "Sluchátka USB"));
    assert!(is_usb_hid_candidate(
        "ROOT\\SYSTEM",
        "",
        "HID-compliant device"
    ));
    assert!(!is_usb_hid_candidate(
        "PCI\\VEN_8086&DEV_1234",
        "Display",
        "Intel UHD"
    ));
    // A class that only starts with the name is not that class.
    assert!(!is_usb_hid_candidate("ROOT\\SYSTEM", "USBDevice", ""));
    // A non-ASCII id and name must neither be sliced mid-character nor fold to
    // an ASCII needle, otherwise the superset would be wider than the rule.
    assert!(!is_usb_hid_candidate("üSÜ\\abc", "Other", "Karta ÜSB"));
}

#[test]
fn only_an_allowlisted_intel_bluetooth_node_passes_the_id_rule() {
    assert!(is_allowed_intel_bluetooth_id(
        "USB\\VID_8087&PID_0026\\5&2a1b3c4d&0&10"
    ));
    assert!(is_allowed_intel_bluetooth_id("usb\\vid_8087&pid_0a2b\\x"));
    // Another vendor, a PID that is not hexadecimal, a missing instance suffix
    // and a different bus are all outside the one node the switch may touch.
    assert!(!is_allowed_intel_bluetooth_id(
        "USB\\VID_8086&PID_0026\\5&2a1b3c4d&0&10"
    ));
    assert!(!is_allowed_intel_bluetooth_id(
        "USB\\VID_8087&PID_0G26\\5&2a1b3c4d&0&10"
    ));
    assert!(!is_allowed_intel_bluetooth_id("USB\\VID_8087&PID_0026"));
    assert!(!is_allowed_intel_bluetooth_id("USB\\VID_8087&PID_0026-5&1"));
    assert!(!is_allowed_intel_bluetooth_id(
        "BTHENUM\\VID_8087&PID_0026\\x"
    ));
    assert!(!is_allowed_intel_bluetooth_id(
        "USB\\VID_8087&PID_0026\\5&a\tb"
    ));
    assert!(!is_allowed_intel_bluetooth_id(
        "USB\\VID_8087&PID_0026\\5&a\"b"
    ));
    assert!(!is_allowed_intel_bluetooth_id(""));
    assert!(!is_allowed_intel_bluetooth_id(&"A".repeat(256)));
}

#[test]
fn the_bluetooth_switch_refuses_a_call_it_must_not_touch() {
    let allowlisted = nul("USB\\VID_8087&PID_0026\\5&2a1b3c4d&0&10");
    let other_vendor = nul("USB\\VID_046D&PID_C52B\\5&1&0&00");
    let too_short = nul("USB\\VID_8087&PID_0026");
    unsafe {
        assert_eq!(
            spanky_set_intel_bluetooth_device_state(std::ptr::null(), 1),
            -1
        );
        // `enable` is exactly 0 or 1; a stray value must not reach
        // `CM_Disable_DevNode` and disable a node the caller wanted enabled.
        assert_eq!(
            spanky_set_intel_bluetooth_device_state(allowlisted.as_ptr(), 2),
            -1
        );
        assert_eq!(
            spanky_set_intel_bluetooth_device_state(too_short.as_ptr(), 1),
            -1
        );
        assert_eq!(
            spanky_set_intel_bluetooth_device_state(other_vendor.as_ptr(), 1),
            -1
        );
    }
}

#[test]
fn a_borderline_ghost_id_is_refused_before_the_phantom_walk() {
    // Every rejected id answers -1 without touching Configuration Manager, so
    // a malformed marshalled string can neither remove a present device nor
    // report the absence of a verdict as a status code.
    for id in [
        "",
        "USB\\",
        "HID\\",
        "ABCDE",
        "USB\\A\tB",
        "HID\\A\rB",
        "USB\\A\"B",
    ] {
        let value = nul(id);
        let answer = unsafe { spanky_remove_disconnected_usb_hid_device(value.as_ptr()) };
        assert_eq!(answer, -1, "{id:?} must be refused");
    }
    assert_eq!(
        unsafe { spanky_remove_disconnected_usb_hid_device(std::ptr::null()) },
        -1
    );
}

#[test]
fn an_over_long_class_name_is_refused_without_a_walk() {
    let too_long = nul(&"D".repeat(64));
    unsafe {
        assert_eq!(
            spanky_get_disconnected_devices_utf8(too_long.as_ptr(), std::ptr::null_mut(), 0),
            -1
        );
        assert_eq!(
            spanky_get_device_inventory_utf8(too_long.as_ptr(), std::ptr::null_mut(), 0),
            -1
        );
    }
}

#[test]
fn the_size_query_contract_matches_the_text_writers() {
    let text = "USB\\VID_046D&PID_C52B\tMouse\tUnknown\t0";
    let mut buffer = vec![0u8; 64];
    unsafe {
        let required = write_text_size_query(text, std::ptr::null_mut(), 0);
        assert_eq!(required, (text.len() + 1) as isize);
        // Zero capacity is a size query even when a buffer is supplied.
        assert_eq!(
            write_text_size_query(text, buffer.as_mut_ptr(), 0),
            required
        );
        assert_eq!(
            write_text_size_query(text, buffer.as_mut_ptr(), buffer.len()),
            text.len() as isize
        );
        assert_eq!(&buffer[..text.len()], text.as_bytes());
        assert_eq!(buffer[text.len()], 0);
        // A supplied but too small buffer answers the capacity negated, so the
        // caller retries instead of publishing a truncated device list.
        assert_eq!(
            write_text_size_query(text, buffer.as_mut_ptr(), text.len()),
            -required
        );
    }
}

#[test]
fn instance_ids_are_folded_once_on_both_sides_of_the_comparison() {
    // The ghost and present walks both pass the raw id through `clean_field`,
    // so one device stays one string, and a separator inside an id cannot split
    // a TSV row the managed side reads back.
    assert_eq!(
        clean_field("USB\\VID_046D&PID_C52B\\5&1".to_string()),
        "USB\\VID_046D&PID_C52B\\5&1"
    );
    assert_eq!(
        clean_field("USB\\VID_046D\tPID_\r\nC52B".to_string()),
        "USB\\VID_046D PID_  C52B"
    );
}
