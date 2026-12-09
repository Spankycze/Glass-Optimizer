use super::disable::*;
use super::exports::*;
use super::read::*;
use std::collections::BTreeMap;

use super::*;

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
fn a_refused_write_stops_the_sweep_where_it_stands() {
    let mut tree = MockTree::new();
    tree.add_device(ROOTS[0], "VID_1", "INST_DENIED", true);
    tree.add_device(ROOTS[0], "VID_2", "INST_LATER", true);
    let denied_dp = format!(r"{}\VID_1\INST_DENIED\Device Parameters", ROOTS[0]);
    tree.set_value_errors.insert(
        (denied_dp, "SelectiveSuspendEnabled".to_string()),
        ERROR_ACCESS_DENIED,
    );

    let outcome = disable_device_power_saving_with(&mut tree);
    assert_eq!(outcome, DisableOutcome::AccessDenied);
    // The first value was written before the refusal, and the device that
    // came after it was never reached.
    assert_eq!(tree.writes.len(), 1);
    assert_eq!(tree.writes[0].1, "EnhancedPowerManagementEnabled");
}

#[test]
fn the_three_value_names_fit_their_fixed_buffers() {
    let values = encode_value_names().expect("jména se vejdou");
    for (value, name) in values.iter().zip(VALUE_NAMES) {
        assert_eq!(from_nul_wide(value), name);
    }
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
fn the_padding_is_the_six_managed_whitespace_units() {
    for unit in [9u16, 10, 11, 12, 13, 32] {
        assert!(is_parse_padding(unit), "U+{unit:04X}");
    }
    for unit in [0u16, 8, 14, u16::from(b'0'), 0xA0] {
        assert!(!is_parse_padding(unit), "U+{unit:04X}");
    }
}

#[test]
fn trimming_keeps_inner_padding_and_the_sign_step_reads_it_after() {
    let units = |text: &str| -> Vec<u16> { text.encode_utf16().collect() };
    assert_eq!(trimmed_units(&units("  42 ")), units("42").as_slice());
    // Only the ends are trimmed; the interior stays as written.
    assert_eq!(trimmed_units(&units(" -4 2 ")), units("-4 2").as_slice());
    assert_eq!(trimmed_units(&units("   ")), &[] as &[u16]);

    assert_eq!(split_sign(&units("-7")), (true, units("7").as_slice()));
    assert_eq!(split_sign(&units("+7")), (false, units("7").as_slice()));
    // A text without a sign keeps every unit.
    assert_eq!(split_sign(&units("7")), (false, units("7").as_slice()));
    assert_eq!(split_sign(&units("-")), (true, &[] as &[u16]));
}

#[test]
fn a_magnitude_refuses_a_non_digit_and_an_overflow() {
    let units = |text: &str| -> Vec<u16> { text.encode_utf16().collect() };
    assert_eq!(magnitude_of(&units("0")), Some(0));
    assert_eq!(magnitude_of(&units("2147483648")), Some(2_147_483_648));
    assert_eq!(magnitude_of(&units("12a")), None);
    // Empty digits read as zero here; the caller refuses emptiness on its own.
    assert_eq!(magnitude_of(&[]), Some(0));
    // Nineteen nines overflow `i64` before the answer is ever built.
    assert_eq!(magnitude_of(&units(&"9".repeat(19))), None);
}

#[test]
fn the_magnitude_fits_only_inside_its_own_sign_limits() {
    assert_eq!(to_i32(false, 0), Some(0));
    assert_eq!(to_i32(false, i32::MAX as i64), Some(i32::MAX));
    assert_eq!(to_i32(false, i32::MAX as i64 + 1), None);
    assert_eq!(to_i32(true, i32::MAX as i64), Some(-i32::MAX));
    // Exactly one past the positive limit is `i32::MIN`, and one more does not fit.
    assert_eq!(to_i32(true, i32::MAX as i64 + 1), Some(i32::MIN));
    assert_eq!(to_i32(true, i32::MAX as i64 + 2), None);
}

#[test]
fn a_signed_and_padded_text_parses_the_way_the_managed_parse_does() {
    let p = |s: &str| parse_i32_units(&s.encode_utf16().collect::<Vec<u16>>());
    assert_eq!(p("  -42 "), Some(-42));
    assert_eq!(p("+7"), Some(7));
    assert_eq!(p("-0"), Some(0));
    assert_eq!(p("-"), None);
    assert_eq!(p("+ 1"), None);
    assert_eq!(p("   "), None);
}

#[test]
fn a_dword_value_is_present_only_when_it_is_not_zero() {
    assert_eq!(
        classify_value(REG_VALUE_TYPE(4), &[0, 0, 0, 0]),
        ValueRead::Present(false)
    );
    assert_eq!(
        classify_value(REG_VALUE_TYPE(4), &[1, 0, 0, 0]),
        ValueRead::Present(true)
    );
    // A dword whose size is not four bytes is a broken value, not a present one.
    assert_eq!(classify_value(REG_VALUE_TYPE(4), &[1, 0]), ValueRead::Error);
}

#[test]
fn a_qword_outside_the_managed_integer_range_defers() {
    assert_eq!(
        classify_value(REG_VALUE_TYPE(11), &0i64.to_le_bytes()),
        ValueRead::Present(false)
    );
    assert_eq!(
        classify_value(REG_VALUE_TYPE(11), &7i64.to_le_bytes()),
        ValueRead::Present(true)
    );
    // Outside `i32` the managed reader answers "present, value unknown".
    assert_eq!(
        classify_value(REG_VALUE_TYPE(11), &(i32::MAX as i64 + 1).to_le_bytes()),
        ValueRead::PresentOther
    );
    assert_eq!(
        classify_value(REG_VALUE_TYPE(11), &[0; 4]),
        ValueRead::Error
    );
}

#[test]
fn a_string_value_is_read_as_its_number_or_defers() {
    let units = |text: &str| -> Vec<u8> {
        text.encode_utf16()
            .flat_map(|unit| unit.to_le_bytes())
            .collect()
    };
    assert_eq!(
        classify_value(REG_VALUE_TYPE(1), &units("0")),
        ValueRead::Present(false)
    );
    assert_eq!(
        classify_value(REG_VALUE_TYPE(2), &units("1")),
        ValueRead::Present(true)
    );
    // A number with padding is still that number.
    assert_eq!(
        classify_value(REG_VALUE_TYPE(1), &units(" 2 ")),
        ValueRead::Present(true)
    );
    // Text that is not a number defers to the CLR rather than reading as zero.
    assert_eq!(
        classify_value(REG_VALUE_TYPE(1), &units("abc")),
        ValueRead::PresentOther
    );
    // An odd byte count cannot be UTF-16 at all.
    assert_eq!(
        classify_value(REG_VALUE_TYPE(1), &[1]),
        ValueRead::PresentOther
    );
}

#[test]
fn a_binary_value_is_present_but_never_read_as_a_number() {
    assert_eq!(
        classify_value(REG_VALUE_TYPE(3), &[1, 2, 3]),
        ValueRead::PresentOther
    );
    // An unusable size still counts as present for the two string kinds only.
    assert_eq!(unsized_answer(REG_VALUE_TYPE(1)), ValueRead::PresentOther);
    assert_eq!(unsized_answer(REG_VALUE_TYPE(2)), ValueRead::PresentOther);
    assert_eq!(unsized_answer(REG_VALUE_TYPE(4)), ValueRead::Error);
    assert_eq!(unsized_answer(REG_VALUE_TYPE(3)), ValueRead::Error);
}

#[test]
fn totals_count_only_instances_that_carry_a_value() {
    let mut totals = Totals::default();
    totals.add(InstanceCounts::default());
    assert_eq!((totals.devices, totals.enabled), (0, 0));
    totals.add(InstanceCounts {
        any: true,
        enabled: false,
    });
    totals.add(InstanceCounts {
        any: true,
        enabled: true,
    });
    // Two devices carry a value; only one of them has a non-zero one.
    assert_eq!((totals.devices, totals.enabled), (2, 1));
}

#[test]
fn a_device_parameters_path_refuses_a_name_that_cannot_fit() {
    let instance = nul_wide("5&1a2b3c4d&0&1");
    let (path, length) = device_parameters_path(&instance)
        .expect("cesta se staví")
        .expect("jméno se vejde");
    assert_eq!(
        from_nul_wide(&path[..length]),
        r"5&1a2b3c4d&0&1\Device Parameters"
    );
    // A name past the fixed buffer refuses the whole answer.
    let huge = nul_wide(&"x".repeat(600));
    assert!(device_parameters_path(&huge).is_none());
    // An empty name has nothing to open, which is a skip rather than a refusal.
    let empty = [0u16];
    assert_eq!(
        device_parameters_path(&empty).map(|path| path.is_none()),
        Some(true)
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
