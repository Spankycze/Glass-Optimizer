//! Disables device power saving across the USB/HID trees through an injectable
//! registry seam so the walk is testable without writing to HKLM.

use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Foundation::{
    ERROR_ACCESS_DENIED, ERROR_FILE_NOT_FOUND, ERROR_MORE_DATA, ERROR_NO_MORE_ITEMS,
    ERROR_PATH_NOT_FOUND, ERROR_SUCCESS, WIN32_ERROR,
};
use windows::Win32::System::Registry::{
    RegEnumKeyExW, RegSetValueExW, HKEY_LOCAL_MACHINE, KEY_SET_VALUE, KEY_WOW64_64KEY, REG_DWORD,
};

use super::{open, open_with_access, wide_small, Key, ROOTS, SUFFIX, VALUE_NAMES};

const ZERO_DWORD: [u8; 4] = 0u32.to_le_bytes();

fn is_not_found(err: WIN32_ERROR) -> bool {
    err == ERROR_FILE_NOT_FOUND || err == ERROR_PATH_NOT_FOUND
}

pub(super) fn build_device_parameters_path(instance_nul: &[u16]) -> Option<([u16; 600], usize)> {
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
pub(super) enum DisableOutcome {
    Completed {
        changed: u32,
        failed: u32,
        last_error: u32,
    },
    AccessDenied,
}

pub(super) trait RegistryTree {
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

pub(super) struct Win32RegistryTree;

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

pub(super) fn disable_device_power_saving_with<T: RegistryTree>(tree: &mut T) -> DisableOutcome {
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
