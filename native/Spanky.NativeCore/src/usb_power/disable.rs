use super::*;

const ZERO_DWORD: [u8; 4] = 0u32.to_le_bytes();

#[derive(Debug, PartialEq, Eq)]
pub(crate) enum DisableOutcome {
    Completed {
        changed: u32,
        failed: u32,
        last_error: u32,
    },
    AccessDenied,
}

pub(crate) trait RegistryTree {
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

pub(crate) struct Win32RegistryTree;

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

/// The sweep's running report, and the one verdict that stops it entirely.
#[derive(Default)]
pub(crate) struct Walk {
    changed: u32,
    failed: u32,
    last_error: u32,
    denied: bool,
}

impl Walk {
    /// Consumes one registry step: `Some(value)` to carry on, `None` when the
    /// branch is skipped or the failure was counted. A refused step latches, so
    /// the caller's next check stops the sweep instead of walking on.
    fn step<T>(&mut self, result: Result<T, WIN32_ERROR>) -> Option<T> {
        match result {
            Ok(value) => Some(value),
            Err(err) if is_not_found(err) => None,
            Err(err) if err == ERROR_ACCESS_DENIED => {
                self.denied = true;
                None
            }
            Err(err) => {
                self.failed = self.failed.saturating_add(1);
                self.last_error = err.0;
                None
            }
        }
    }

    /// The verdict a refused step leaves behind, or `None` when nothing was
    /// refused and the sweep may finish its report.
    fn access_verdict(&self) -> Option<DisableOutcome> {
        self.denied.then_some(DisableOutcome::AccessDenied)
    }

    /// One instance's `Device Parameters` key with all three values zeroed. A
    /// device whose writes were not all accepted counts as a failure, never as
    /// changed.
    fn disable_instance<T: RegistryTree>(
        &mut self,
        tree: &mut T,
        parent: &T::KeyHandle,
        instance_nul: &[u16],
        values: &[[u16; 64]; 3],
    ) {
        let Some((buffer, length)) = build_device_parameters_path(instance_nul) else {
            self.failed = self.failed.saturating_add(1);
            self.last_error = ERROR_MORE_DATA.0;
            return;
        };
        let Some(key) = self.step(tree.open_write(parent, &buffer[..length])) else {
            return;
        };
        for value_name in values {
            if self.step(tree.set_dword_zero(&key, value_name)).is_none() {
                return;
            }
        }
        self.changed = self.changed.saturating_add(1);
    }
}

/// The three value names the sweep writes, each NUL-terminated inside its fixed
/// buffer. `None` means a name does not fit, which the report counts as failure.
pub(crate) fn encode_value_names() -> Option<[[u16; 64]; 3]> {
    let mut encoded = [[0u16; 64]; 3];
    for (index, value_name) in VALUE_NAMES.iter().enumerate() {
        encoded[index] = wide_small::<64>(value_name)?;
    }
    Some(encoded)
}

pub(crate) fn disable_device_power_saving_with<T: RegistryTree>(tree: &mut T) -> DisableOutcome {
    let Some(encoded_values) = encode_value_names() else {
        return DisableOutcome::Completed {
            changed: 0,
            failed: 1,
            last_error: ERROR_MORE_DATA.0,
        };
    };

    let mut walk = Walk::default();
    'roots: for root in ROOTS {
        if walk.denied {
            break;
        }
        let Some(root_key) = walk.step(tree.open_root(root)) else {
            continue;
        };
        let Some(device_names) = walk.step(tree.enum_subkey_names(&root_key)) else {
            continue;
        };
        for device in device_names {
            if walk.denied {
                break 'roots;
            }
            let Some(device_key) = walk.step(tree.open_read(&root_key, &device)) else {
                continue;
            };
            let Some(instance_names) = walk.step(tree.enum_subkey_names(&device_key)) else {
                continue;
            };
            for instance in instance_names {
                if walk.denied {
                    break 'roots;
                }
                walk.disable_instance(tree, &device_key, &instance, &encoded_values);
            }
        }
    }
    if let Some(outcome) = walk.access_verdict() {
        return outcome;
    }

    DisableOutcome::Completed {
        changed: walk.changed,
        failed: walk.failed,
        last_error: walk.last_error,
    }
}
