use super::*;

pub(crate) fn set_run_value(name: &str, value: &str) -> io::Result<()> {
    let key = open_run_key()?;
    let name = wide(name);
    let units: Vec<u16> = value.encode_utf16().chain(std::iter::once(0)).collect();
    let bytes: Vec<u8> = units.iter().flat_map(|unit| unit.to_le_bytes()).collect();
    // SAFETY: Klíč je platný, název i data žijí po celé volání a velikost je v bajtech.
    let status = unsafe {
        RegSetValueExW(
            key.0,
            PCWSTR(name.as_ptr()),
            None,
            REG_VALUE_TYPE(REG_SZ.0),
            Some(&bytes),
        )
    };
    registry_status(status)
}

pub(crate) fn delete_run_value(name: &str) -> io::Result<()> {
    let key = open_run_key()?;
    let name = wide(name);
    // SAFETY: Klíč je platný a název je null-terminated UTF-16.
    let status = unsafe { RegDeleteValueW(key.0, PCWSTR(name.as_ptr())) };
    if status == ERROR_FILE_NOT_FOUND {
        Ok(())
    } else {
        registry_status(status)
    }
}

pub(crate) fn open_run_key() -> io::Result<RegistryKey> {
    let subkey = wide(RUN_KEY);
    let mut handle = HKEY::default();
    // SAFETY: Cesta je null-terminated UTF-16 a handle je writable lokální proměnná.
    let status = unsafe {
        RegCreateKeyExW(
            HKEY_CURRENT_USER,
            PCWSTR(subkey.as_ptr()),
            None,
            PCWSTR::null(),
            REG_OPEN_CREATE_OPTIONS(0),
            KEY_SET_VALUE,
            None,
            &mut handle,
            None,
        )
    };
    registry_status(status)?;
    Ok(RegistryKey(handle))
}

pub(crate) fn registry_status(status: windows::Win32::Foundation::WIN32_ERROR) -> io::Result<()> {
    if status == ERROR_SUCCESS {
        Ok(())
    } else {
        Err(io::Error::from_raw_os_error(status.0 as i32))
    }
}

pub(crate) fn wide(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

pub(crate) struct RegistryKey(HKEY);

impl Drop for RegistryKey {
    fn drop(&mut self) {
        // SAFETY: Instance vlastní pouze úspěšně otevřený klíč.
        let _ = unsafe { RegCloseKey(self.0) };
    }
}
