use std::panic::{catch_unwind, AssertUnwindSafe};

use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Foundation::{
    ERROR_ACCESS_DENIED, ERROR_FILE_NOT_FOUND, ERROR_MORE_DATA, ERROR_NO_MORE_ITEMS,
    ERROR_PATH_NOT_FOUND, ERROR_SUCCESS, WIN32_ERROR,
};
use windows::Win32::System::Registry::{
    RegCloseKey, RegEnumKeyExW, RegOpenKeyExW, RegQueryValueExW, RegSetValueExW, HKEY,
    HKEY_LOCAL_MACHINE, KEY_READ, KEY_SET_VALUE, KEY_WOW64_64KEY, REG_DWORD, REG_SAM_FLAGS,
    REG_VALUE_TYPE,
};

const VALUE_NAMES: [&str; 3] = [
    "EnhancedPowerManagementEnabled",
    "SelectiveSuspendEnabled",
    "DeviceSelectiveSuspended",
];
const ROOTS: [&str; 3] = [
    r"SYSTEM\CurrentControlSet\Enum\USB",
    r"SYSTEM\CurrentControlSet\Enum\USBSTOR",
    r"SYSTEM\CurrentControlSet\Enum\HID",
];
const SUFFIX: &[u16] = &[
    b'\\' as u16,
    b'D' as u16,
    b'e' as u16,
    b'v' as u16,
    b'i' as u16,
    b'c' as u16,
    b'e' as u16,
    b' ' as u16,
    b'P' as u16,
    b'a' as u16,
    b'r' as u16,
    b'a' as u16,
    b'm' as u16,
    b'e' as u16,
    b't' as u16,
    b'e' as u16,
    b'r' as u16,
    b's' as u16,
    0,
];
const MAX_VALUE_BYTES: usize = 64 * 1024;

struct Key(HKEY);

impl Drop for Key {
    fn drop(&mut self) {
        unsafe {
            let _ = RegCloseKey(self.0);
        }
    }
}

fn wide_small<const N: usize>(text: &str) -> Option<[u16; N]> {
    let mut units = [0u16; N];
    for (index, unit) in text.encode_utf16().enumerate() {
        if index + 1 >= N {
            return None;
        }
        units[index] = unit;
    }
    Some(units)
}

fn open_with_access(parent: HKEY, path: &[u16], access: REG_SAM_FLAGS) -> Result<Key, WIN32_ERROR> {
    let mut key = HKEY::default();
    let status = unsafe { RegOpenKeyExW(parent, PCWSTR(path.as_ptr()), Some(0), access, &mut key) };
    if status == ERROR_SUCCESS {
        Ok(Key(key))
    } else {
        Err(status)
    }
}

fn open(parent: HKEY, path: &[u16]) -> Result<Key, WIN32_ERROR> {
    open_with_access(parent, path, KEY_READ | KEY_WOW64_64KEY)
}

fn enum_subkeys(parent: HKEY, mut visit: impl FnMut(&[u16]) -> Option<()>) -> Option<()> {
    let mut buffer = [0u16; 512];
    let mut index = 0u32;
    loop {
        let mut units = buffer.len() as u32;
        let status = unsafe {
            RegEnumKeyExW(
                parent,
                index,
                Some(PWSTR(buffer.as_mut_ptr())),
                &mut units,
                None,
                None,
                None,
                None,
            )
        };
        if status == ERROR_NO_MORE_ITEMS {
            return Some(());
        }
        if status != ERROR_SUCCESS {
            return None;
        }
        let written = (units as usize).min(buffer.len().saturating_sub(1));
        visit(&buffer[..=written])?;
        index += 1;
        if index >= 100_000 {
            return None;
        }
    }
}

#[derive(Clone, Copy)]
enum ValueRead {
    Absent,
    Present(bool),
    PresentOther,
    Error,
}

fn parse_i32_units(units: &[u16]) -> Option<i32> {
    let mut units = units;
    while let Some((&first, rest)) = units.split_first() {
        if !matches!(first, 9..=13 | 32) {
            break;
        }
        units = rest;
    }
    while let Some((&last, rest)) = units.split_last() {
        if !matches!(last, 9..=13 | 32) {
            break;
        }
        units = rest;
    }
    let (negative, digits) = match units.split_first() {
        Some((&unit, rest)) if unit == b'-' as u16 => (true, rest),
        Some((&unit, rest)) if unit == b'+' as u16 => (false, rest),
        _ => (false, units),
    };
    if digits.is_empty() {
        return None;
    }
    let mut magnitude = 0i64;
    for &unit in digits {
        if !(b'0' as u16..=b'9' as u16).contains(&unit) {
            return None;
        }
        magnitude = magnitude
            .checked_mul(10)?
            .checked_add((unit - b'0' as u16) as i64)?;
    }
    if negative {
        if magnitude == i32::MAX as i64 + 1 {
            Some(i32::MIN)
        } else if magnitude <= i32::MAX as i64 {
            Some(-(magnitude as i32))
        } else {
            None
        }
    } else if magnitude <= i32::MAX as i64 {
        Some(magnitude as i32)
    } else {
        None
    }
}

fn read_nonzero(key: &Key, name: &[u16]) -> ValueRead {
    let mut inline = [0u8; 8];
    let mut heap = None;
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = inline.len() as u32;
    let mut status = unsafe {
        RegQueryValueExW(
            key.0,
            PCWSTR(name.as_ptr()),
            None,
            Some(&mut kind),
            Some(inline.as_mut_ptr()),
            Some(&mut bytes),
        )
    };
    if status == ERROR_FILE_NOT_FOUND {
        return ValueRead::Absent;
    }
    if status == ERROR_MORE_DATA {
        let needed = bytes as usize;
        if needed == 0 || needed > MAX_VALUE_BYTES {
            return if matches!(kind.0, 1 | 2) {
                ValueRead::PresentOther
            } else {
                ValueRead::Error
            };
        }
        let heap_buf = heap.insert(vec![0u8; needed]);
        bytes = needed as u32;
        status = unsafe {
            RegQueryValueExW(
                key.0,
                PCWSTR(name.as_ptr()),
                None,
                Some(&mut kind),
                Some(heap_buf.as_mut_ptr()),
                Some(&mut bytes),
            )
        };
    }
    if status == ERROR_FILE_NOT_FOUND {
        return ValueRead::Absent;
    }
    if status != ERROR_SUCCESS {
        return ValueRead::Error;
    }
    let data = heap.as_deref().unwrap_or(&inline[..]);
    let taken = (bytes as usize).min(data.len());
    let data = &data[..taken];
    match kind.0 {
        4 if data.len() == 4 => {
            ValueRead::Present(u32::from_le_bytes(data.try_into().unwrap_or([0; 4])) != 0)
        }
        11 if data.len() == 8 => {
            let value = i64::from_le_bytes(data.try_into().unwrap_or([0; 8]));
            if !(i32::MIN as i64..=i32::MAX as i64).contains(&value) {
                ValueRead::PresentOther
            } else {
                ValueRead::Present(value != 0)
            }
        }
        1 | 2 if data.len().is_multiple_of(2) => {
            let mut units: Vec<u16> = data
                .as_chunks::<2>()
                .0
                .iter()
                .map(|pair| u16::from_le_bytes(*pair))
                .collect();
            if units.last() == Some(&0) {
                units.pop();
            }
            parse_i32_units(&units)
                .map(|value| ValueRead::Present(value != 0))
                .unwrap_or(ValueRead::PresentOther)
        }
        4 | 11 => ValueRead::Error,
        _ => ValueRead::PresentOther,
    }
}

pub(crate) fn counts() -> Option<(u32, u32)> {
    let mut total = 0u32;
    let mut enabled = 0u32;
    for root in ROOTS {
        let root_path = wide_small::<128>(root)?;
        let root_key = match open(HKEY_LOCAL_MACHINE, &root_path) {
            Ok(key) => key,
            Err(error) if error == ERROR_FILE_NOT_FOUND || error == ERROR_PATH_NOT_FOUND => {
                continue
            }
            Err(_) => return None,
        };
        enum_subkeys(root_key.0, |a| {
            let a_key = match open(root_key.0, a) {
                Ok(key) => key,
                Err(error) if error == ERROR_FILE_NOT_FOUND || error == ERROR_PATH_NOT_FOUND => {
                    return Some(());
                }
                Err(_) => return None,
            };
            enum_subkeys(a_key.0, |b| {
                let mut path = [0u16; 600];
                let count = b.len().saturating_sub(1);
                if count + SUFFIX.len() > path.len() {
                    return None;
                }
                path[..count].copy_from_slice(&b[..count]);
                path[count..count + SUFFIX.len()].copy_from_slice(SUFFIX);
                let dp = match open(a_key.0, &path[..count + SUFFIX.len()]) {
                    Ok(key) => key,
                    Err(_) => return Some(()),
                };
                let mut has_any = false;
                let mut any_enabled = false;
                for value_name in VALUE_NAMES {
                    let name = wide_small::<64>(value_name)?;
                    match read_nonzero(&dp, &name) {
                        ValueRead::Absent => {}
                        ValueRead::Present(false) => has_any = true,
                        ValueRead::Present(true) => {
                            has_any = true;
                            any_enabled = true;
                        }
                        ValueRead::PresentOther => has_any = true,
                        ValueRead::Error => return Some(()),
                    }
                }
                if has_any {
                    total += 1;
                    if any_enabled {
                        enabled += 1;
                    }
                }
                Some(())
            })
        })?;
    }
    Some((total, enabled))
}

const ZERO_DWORD: [u8; 4] = 0u32.to_le_bytes();

/// Return codes for [`spanky_usb_power_disable_device_power_saving`].
pub const USB_POWER_OK: i32 = 0;
pub const USB_POWER_ACCESS_DENIED: i32 = 1;
pub const USB_POWER_ERROR: i32 = -1;

fn is_not_found(err: WIN32_ERROR) -> bool {
    err == ERROR_FILE_NOT_FOUND || err == ERROR_PATH_NOT_FOUND
}

fn build_device_parameters_path(instance_nul: &[u16]) -> Option<([u16; 600], usize)> {
    let count = instance_nul.len().saturating_sub(1);
    if count == 0 || count + SUFFIX.len() > 600 {
        return None;
    }
    let mut path = [0u16; 600];
    path[..count].copy_from_slice(&instance_nul[..count]);
    path[count..count + SUFFIX.len()].copy_from_slice(SUFFIX);
    Some((path, count + SUFFIX.len()))
}

#[derive(Debug, PartialEq, Eq)]
enum DisableOutcome {
    Completed {
        changed: u32,
        failed: u32,
        last_error: u32,
    },
    AccessDenied,
}

trait RegistryTree {
    type KeyHandle;

    fn open_root(&self, root: &str) -> Result<Self::KeyHandle, WIN32_ERROR>;
    fn enum_subkey_names(&self, parent: &Self::KeyHandle) -> Result<Vec<Vec<u16>>, WIN32_ERROR>;
    fn open_read(
        &self,
        parent: &Self::KeyHandle,
        subkey_nul: &[u16],
    ) -> Result<Self::KeyHandle, WIN32_ERROR>;
    fn open_write(
        &self,
        parent: &Self::KeyHandle,
        subkey_nul: &[u16],
    ) -> Result<Self::KeyHandle, WIN32_ERROR>;
    fn set_dword_zero(
        &mut self,
        key: &Self::KeyHandle,
        value_name_nul: &[u16],
    ) -> Result<(), WIN32_ERROR>;
}

struct Win32RegistryTree;

impl RegistryTree for Win32RegistryTree {
    type KeyHandle = Key;

    fn open_root(&self, root: &str) -> Result<Self::KeyHandle, WIN32_ERROR> {
        let Some(root_path) = wide_small::<128>(root) else {
            return Err(ERROR_PATH_NOT_FOUND);
        };
        open(HKEY_LOCAL_MACHINE, &root_path)
    }

    fn enum_subkey_names(&self, parent: &Self::KeyHandle) -> Result<Vec<Vec<u16>>, WIN32_ERROR> {
        let mut names = Vec::new();
        let mut buffer = [0u16; 512];
        let mut index = 0u32;
        loop {
            let mut units = buffer.len() as u32;
            let status = unsafe {
                RegEnumKeyExW(
                    parent.0,
                    index,
                    Some(PWSTR(buffer.as_mut_ptr())),
                    &mut units,
                    None,
                    None,
                    None,
                    None,
                )
            };
            if status == ERROR_NO_MORE_ITEMS {
                return Ok(names);
            }
            if status != ERROR_SUCCESS {
                return Err(status);
            }
            let written = (units as usize).min(buffer.len().saturating_sub(1));
            let mut entry = Vec::with_capacity(written + 1);
            entry.extend_from_slice(&buffer[..written]);
            entry.push(0);
            names.push(entry);
            index += 1;
            if index >= 100_000 {
                return Err(ERROR_MORE_DATA);
            }
        }
    }

    fn open_read(
        &self,
        parent: &Self::KeyHandle,
        subkey_nul: &[u16],
    ) -> Result<Self::KeyHandle, WIN32_ERROR> {
        open(parent.0, subkey_nul)
    }

    fn open_write(
        &self,
        parent: &Self::KeyHandle,
        subkey_nul: &[u16],
    ) -> Result<Self::KeyHandle, WIN32_ERROR> {
        open_with_access(parent.0, subkey_nul, KEY_SET_VALUE | KEY_WOW64_64KEY)
    }

    fn set_dword_zero(
        &mut self,
        key: &Self::KeyHandle,
        value_name_nul: &[u16],
    ) -> Result<(), WIN32_ERROR> {
        let status = unsafe {
            RegSetValueExW(
                key.0,
                PCWSTR(value_name_nul.as_ptr()),
                Some(0),
                REG_DWORD,
                Some(&ZERO_DWORD),
            )
        };
        if status == ERROR_SUCCESS {
            Ok(())
        } else {
            Err(status)
        }
    }
}

fn disable_device_power_saving_with<T: RegistryTree>(tree: &mut T) -> DisableOutcome {
    let mut encoded_values = [[0u16; 64]; 3];
    for (idx, value_name) in VALUE_NAMES.iter().enumerate() {
        let Some(wide) = wide_small::<64>(value_name) else {
            return DisableOutcome::Completed {
                changed: 0,
                failed: 1,
                last_error: ERROR_MORE_DATA.0,
            };
        };
        encoded_values[idx] = wide;
    }

    let mut changed = 0u32;
    let mut failed = 0u32;
    let mut last_error = 0u32;

    for root in ROOTS {
        let root_key = match tree.open_root(root) {
            Ok(key) => key,
            Err(err) if is_not_found(err) => continue,
            Err(err) if err == ERROR_ACCESS_DENIED => return DisableOutcome::AccessDenied,
            Err(err) => {
                failed = failed.saturating_add(1);
                last_error = err.0;
                continue;
            }
        };

        let a_names = match tree.enum_subkey_names(&root_key) {
            Ok(names) => names,
            Err(err) if err == ERROR_ACCESS_DENIED => return DisableOutcome::AccessDenied,
            Err(err) => {
                failed = failed.saturating_add(1);
                last_error = err.0;
                continue;
            }
        };

        for a in a_names {
            let a_key = match tree.open_read(&root_key, &a) {
                Ok(key) => key,
                Err(err) if is_not_found(err) => continue,
                Err(err) if err == ERROR_ACCESS_DENIED => return DisableOutcome::AccessDenied,
                Err(err) => {
                    failed = failed.saturating_add(1);
                    last_error = err.0;
                    continue;
                }
            };

            let b_names = match tree.enum_subkey_names(&a_key) {
                Ok(names) => names,
                Err(err) if err == ERROR_ACCESS_DENIED => return DisableOutcome::AccessDenied,
                Err(err) => {
                    failed = failed.saturating_add(1);
                    last_error = err.0;
                    continue;
                }
            };

            for b in b_names {
                let Some((dp_buf, dp_len)) = build_device_parameters_path(&b) else {
                    failed = failed.saturating_add(1);
                    last_error = ERROR_MORE_DATA.0;
                    continue;
                };
                let dp_key = match tree.open_write(&a_key, &dp_buf[..dp_len]) {
                    Ok(key) => key,
                    Err(err) if is_not_found(err) => continue,
                    Err(err) if err == ERROR_ACCESS_DENIED => return DisableOutcome::AccessDenied,
                    Err(err) => {
                        failed = failed.saturating_add(1);
                        last_error = err.0;
                        continue;
                    }
                };

                let mut device_ok = true;
                for value_name in &encoded_values {
                    match tree.set_dword_zero(&dp_key, value_name) {
                        Ok(()) => {}
                        Err(err) if err == ERROR_ACCESS_DENIED => {
                            return DisableOutcome::AccessDenied;
                        }
                        Err(err) => {
                            failed = failed.saturating_add(1);
                            last_error = err.0;
                            device_ok = false;
                            break;
                        }
                    }
                }
                if device_ok {
                    changed = changed.saturating_add(1);
                }
            }
        }
    }

    DisableOutcome::Completed {
        changed,
        failed,
        last_error,
    }
}

/// Recursively disables USB, USBSTOR, and HID device power saving under HKLM
/// `SYSTEM\CurrentControlSet\Enum\{USB,USBSTOR,HID}\<device>\<instance>\Device Parameters`
/// by writing DWORD `0` to `EnhancedPowerManagementEnabled`, `SelectiveSuspendEnabled`,
/// and `DeviceSelectiveSuspended`.
///
/// Returns:
/// - `0` (`USB_POWER_OK`): completed; `*out_changed` holds updated device count,
///   `*out_failed` holds non-fatal per-device error count, `*out_error` holds last Win32 error.
/// - `1` (`USB_POWER_ACCESS_DENIED`): aborted on `ERROR_ACCESS_DENIED` (`*out_error = 5`).
/// - `-1` (`USB_POWER_ERROR`): invalid null output pointer or internal panic.
///
/// # Safety
/// `out_changed`, `out_failed`, and `out_error` must be valid, writable pointers.
#[no_mangle]
pub unsafe extern "C" fn spanky_usb_power_disable_device_power_saving(
    out_changed: *mut u32,
    out_failed: *mut u32,
    out_error: *mut i32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if out_changed.is_null() || out_failed.is_null() || out_error.is_null() {
            return USB_POWER_ERROR;
        }
        *out_changed = 0;
        *out_failed = 0;
        *out_error = 0;

        let mut tree = Win32RegistryTree;
        match disable_device_power_saving_with(&mut tree) {
            DisableOutcome::Completed {
                changed,
                failed,
                last_error,
            } => {
                *out_changed = changed;
                *out_failed = failed;
                *out_error = last_error as i32;
                USB_POWER_OK
            }
            DisableOutcome::AccessDenied => {
                *out_error = ERROR_ACCESS_DENIED.0 as i32;
                USB_POWER_ACCESS_DENIED
            }
        }
    }))
    .unwrap_or(USB_POWER_ERROR)
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::BTreeMap;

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

        fn enum_subkey_names(
            &self,
            parent: &Self::KeyHandle,
        ) -> Result<Vec<Vec<u16>>, WIN32_ERROR> {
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
}
