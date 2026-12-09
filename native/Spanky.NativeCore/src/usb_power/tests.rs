use std::collections::BTreeMap;

use windows::Win32::Foundation::{ERROR_ACCESS_DENIED, ERROR_FILE_NOT_FOUND, WIN32_ERROR};

use super::disable::{
    build_device_parameters_path, disable_device_power_saving_with, DisableOutcome, RegistryTree,
};
use super::exports::{spanky_usb_power_disable_device_power_saving, USB_POWER_ERROR};
use super::read::parse_i32_units;
use super::ROOTS;

fn nul_wide(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

fn from_nul_wide(units: &[u16]) -> String {
    let end = units.iter().position(|&u| u == 0).unwrap_or(units.len());
    String::from_utf16_lossy(&units[..end])
}

struct MockTree {
    children: BTreeMap<String, Vec<String>>,
    open_write_errors: BTreeMap<String, WIN32_ERROR>,
    set_value_errors: BTreeMap<(String, String), WIN32_ERROR>,
    writes: Vec<(String, String)>,
}

impl MockTree {
    fn new() -> Self {
        Self {
            children: BTreeMap::new(),
            open_write_errors: BTreeMap::new(),
            set_value_errors: BTreeMap::new(),
            writes: Vec::new(),
        }
    }

    fn add_device(&mut self, root: &str, a: &str, b: &str, has_dp: bool) {
        let root_list = self.children.entry(root.to_string()).or_default();
        if !root_list.iter().any(|existing| existing == a) {
            root_list.push(a.to_string());
        }
        let a_path = format!(r"{root}\{a}");
        let a_list = self.children.entry(a_path.clone()).or_default();
        if !a_list.iter().any(|existing| existing == b) {
            a_list.push(b.to_string());
        }
        if has_dp {
            let dp_path = format!(r"{a_path}\{b}\Device Parameters");
            self.children.entry(dp_path).or_default();
        }
    }
}

impl RegistryTree for MockTree {
    type KeyHandle = String;

    fn open_root(&self, root: &str) -> Result<Self::KeyHandle, WIN32_ERROR> {
        if self.children.contains_key(root) {
            Ok(root.to_string())
        } else {
            Err(ERROR_FILE_NOT_FOUND)
        }
    }

    fn enum_subkey_names(&self, parent: &Self::KeyHandle) -> Result<Vec<Vec<u16>>, WIN32_ERROR> {
        let list = self.children.get(parent).cloned().unwrap_or_default();
        Ok(list.into_iter().map(|s| nul_wide(&s)).collect())
    }

    fn open_read(
        &self,
        parent: &Self::KeyHandle,
        subkey_nul: &[u16],
    ) -> Result<Self::KeyHandle, WIN32_ERROR> {
        let full = format!(r"{parent}\{}", from_nul_wide(subkey_nul));
        if self.children.contains_key(&full) {
            Ok(full)
        } else {
            Err(ERROR_FILE_NOT_FOUND)
        }
    }

    fn open_write(
        &self,
        parent: &Self::KeyHandle,
        subkey_nul: &[u16],
    ) -> Result<Self::KeyHandle, WIN32_ERROR> {
        let full = format!(r"{parent}\{}", from_nul_wide(subkey_nul));
        if let Some(&err) = self.open_write_errors.get(&full) {
            return Err(err);
        }
        if self.children.contains_key(&full) {
            Ok(full)
        } else {
            Err(ERROR_FILE_NOT_FOUND)
        }
    }

    fn set_dword_zero(
        &mut self,
        key: &Self::KeyHandle,
        value_name_nul: &[u16],
    ) -> Result<(), WIN32_ERROR> {
        let name = from_nul_wide(value_name_nul);
        if let Some(&err) = self.set_value_errors.get(&(key.clone(), name.clone())) {
            return Err(err);
        }
        self.writes.push((key.clone(), name));
        Ok(())
    }
}

#[test]
fn builds_device_parameters_path_and_rejects_oversized() {
    let inst = nul_wide("5&1a2b3c4d&0&1");
    let (buf, len) = build_device_parameters_path(&inst).expect("valid instance");
    assert_eq!(
        from_nul_wide(&buf[..len]),
        r"5&1a2b3c4d&0&1\Device Parameters"
    );

    let huge = nul_wide(&"x".repeat(600));
    assert!(build_device_parameters_path(&huge).is_none());
}

#[test]
fn disable_writes_all_three_values_and_skips_missing_device_parameters() {
    let mut tree = MockTree::new();
    tree.add_device(ROOTS[0], "VID_1234", "INST_1", true);
    tree.add_device(ROOTS[0], "VID_1234", "INST_NO_DP", false);
    tree.add_device(ROOTS[2], "HID_0001", "INST_2", true);

    let outcome = disable_device_power_saving_with(&mut tree);
    assert_eq!(
        outcome,
        DisableOutcome::Completed {
            changed: 2,
            failed: 0,
            last_error: 0,
        }
    );
    assert_eq!(tree.writes.len(), 6);
    assert!(tree
        .writes
        .iter()
        .any(|(_, v)| v == "EnhancedPowerManagementEnabled"));
    assert!(tree
        .writes
        .iter()
        .any(|(_, v)| v == "SelectiveSuspendEnabled"));
    assert!(tree
        .writes
        .iter()
        .any(|(_, v)| v == "DeviceSelectiveSuspended"));
}

#[test]
fn disable_aborts_immediately_on_access_denied() {
    let mut tree = MockTree::new();
    tree.add_device(ROOTS[0], "VID_1234", "INST_1", true);
    tree.add_device(ROOTS[1], "DISK_1", "INST_2", true);
    let denied_dp = format!(r"{}\VID_1234\INST_1\Device Parameters", ROOTS[0]);
    tree.open_write_errors
        .insert(denied_dp, ERROR_ACCESS_DENIED);

    let outcome = disable_device_power_saving_with(&mut tree);
    assert_eq!(outcome, DisableOutcome::AccessDenied);
    assert!(tree.writes.is_empty());
}

#[test]
fn disable_counts_non_fatal_device_error_and_continues() {
    let mut tree = MockTree::new();
    tree.add_device(ROOTS[0], "VID_1", "INST_FAIL", true);
    tree.add_device(ROOTS[0], "VID_2", "INST_OK", true);
    let fail_dp = format!(r"{}\VID_1\INST_FAIL\Device Parameters", ROOTS[0]);
    tree.set_value_errors.insert(
        (fail_dp, "SelectiveSuspendEnabled".to_string()),
        WIN32_ERROR(19),
    );

    let outcome = disable_device_power_saving_with(&mut tree);
    assert_eq!(
        outcome,
        DisableOutcome::Completed {
            changed: 1,
            failed: 1,
            last_error: 19,
        }
    );
}

#[test]
fn ffi_rejects_null_output_pointers_without_touching_hklm() {
    let mut changed = 0u32;
    let mut failed = 0u32;
    let mut err = 0i32;
    assert_eq!(
        unsafe {
            spanky_usb_power_disable_device_power_saving(
                std::ptr::null_mut(),
                &mut failed,
                &mut err,
            )
        },
        USB_POWER_ERROR
    );
    assert_eq!(
        unsafe {
            spanky_usb_power_disable_device_power_saving(
                &mut changed,
                std::ptr::null_mut(),
                &mut err,
            )
        },
        USB_POWER_ERROR
    );
    assert_eq!(
        unsafe {
            spanky_usb_power_disable_device_power_saving(
                &mut changed,
                &mut failed,
                std::ptr::null_mut(),
            )
        },
        USB_POWER_ERROR
    );
}

#[test]
fn parse_i32_units_handles_bounds_and_whitespace() {
    let p = |s: &str| parse_i32_units(&s.encode_utf16().collect::<Vec<u16>>());
    assert_eq!(p(" 42 "), Some(42));
    assert_eq!(p("-2147483648"), Some(i32::MIN));
    assert_eq!(p("2147483647"), Some(i32::MAX));
    assert_eq!(p("2147483648"), None);
    assert_eq!(p("abc"), None);
}
