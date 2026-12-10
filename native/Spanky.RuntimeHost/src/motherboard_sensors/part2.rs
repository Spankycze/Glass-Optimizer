use super::*;
use super::part1::*;

/// Restores the original address register first; its failure outweighs the read.
pub(super) fn finish_register_guard(
    guard: RuntimeRegisterGuard<'_>,
    result: io::Result<u8>,
) -> io::Result<u8> {
    match guard.finish() {
        Ok(()) => result,
        Err(error) => Err(error),
    }
}

impl<'a> ConfigModeGuard<'a> {
    pub(super) fn enter(pawn: &'a PawnIo, restored: &'a Cell<bool>) -> io::Result<Self> {
        let guard = Self {
            pawn,
            restored,
            original_logical_device: None,
            active: true,
        };
        for value in [0x87, 0x01, 0x55, 0x55] {
            if let Err(error) = write_port(pawn, REGISTER_PORT, value) {
                let restoration = guard.finish();
                return Err(restoration.err().unwrap_or(error));
            }
        }
        Ok(guard)
    }

    pub(super) fn capture_logical_device(&mut self) -> io::Result<()> {
        let values =
            self.pawn
                .execute("ioctl_superio_inb", &[i64::from(DEVICE_SELECT_REGISTER)], 1)?;
        let value = values.first().copied().ok_or_else(|| {
            io::Error::new(io::ErrorKind::InvalidData, "PawnIO nevrátil SuperIO LDN")
        })?;
        self.original_logical_device = Some(u8::try_from(value).map_err(|_| {
            io::Error::new(io::ErrorKind::InvalidData, "Neplatná SuperIO LDN hodnota")
        })?);
        Ok(())
    }

    pub(super) fn finish(mut self) -> io::Result<()> {
        if !self.active {
            return Ok(());
        }
        let result = self.restore();
        if result.is_ok() {
            self.active = false;
        }
        result
    }

    pub(super) fn restore(&self) -> io::Result<()> {
        let mut first_error = None;
        if let Some(logical_device) = self.original_logical_device {
            if let Err(error) = write_superio(self.pawn, DEVICE_SELECT_REGISTER, logical_device) {
                first_error = Some(error);
            } else {
                let values =
                    self.pawn
                        .execute("ioctl_superio_inb", &[i64::from(DEVICE_SELECT_REGISTER)], 1);
                if !matches!(values.as_ref().ok().and_then(|v| v.first().copied()), Some(value) if value == i64::from(logical_device))
                {
                    first_error = Some(io::Error::other("SuperIO LDN nebyla obnovena"));
                }
            }
        }
        for (port, value) in [
            (REGISTER_PORT, CONFIGURATION_CONTROL_REGISTER),
            (VALUE_PORT, CONFIGURATION_CONTROL_REGISTER),
        ] {
            if let Err(error) = write_port(self.pawn, port, value) {
                if first_error.is_none() {
                    first_error = Some(error);
                }
            }
        }
        match first_error {
            Some(error) => Err(error),
            None => Ok(()),
        }
    }
}

impl Drop for ConfigModeGuard<'_> {
    fn drop(&mut self) {
        if self.active && self.restore().is_err() {
            self.restored.set(false);
        }
    }
}

impl RuntimeRegisterGuard<'_> {
    pub(super) fn finish(mut self) -> io::Result<()> {
        if !self.active {
            return Ok(());
        }
        let result = self.restore();
        if result.is_ok() {
            self.active = false;
        }
        result
    }

    pub(super) fn restore(&self) -> io::Result<()> {
        write_port(self.pawn, self.address_register, self.original)?;
        if read_port(self.pawn, self.address_register)? != self.original {
            self.restored.set(false);
            return Err(io::Error::other("SuperIO address register nebyl obnoven"));
        }
        Ok(())
    }
}

impl Drop for RuntimeRegisterGuard<'_> {
    fn drop(&mut self) {
        if self.active && self.restore().is_err() {
            self.restored.set(false);
        }
    }
}

pub(super) fn read_bios_string(name: &str) -> Option<String> {
    let subkey = wide(BIOS_KEY);
    let value_name = wide(name);
    for view in [KEY_WOW64_64KEY, KEY_WOW64_32KEY] {
        let mut handle = HKEY::default();
        // SAFETY: Oba řetězce jsou null-terminated UTF-16 a handle je platný výstup.
        let status = unsafe {
            RegOpenKeyExW(
                HKEY_LOCAL_MACHINE,
                PCWSTR(subkey.as_ptr()),
                Some(0),
                KEY_READ | view,
                &mut handle,
            )
        };
        if status != ERROR_SUCCESS {
            continue;
        }
        let key = RegistryKey(handle);
        let mut kind = REG_VALUE_TYPE::default();
        let mut bytes = [0_u8; 4096];
        let mut size = bytes.len() as u32;
        // SAFETY: Buffer a velikost odpovídají kontraktu RegQueryValueExW.
        let status = unsafe {
            RegQueryValueExW(
                key.0,
                PCWSTR(value_name.as_ptr()),
                None,
                Some(&mut kind),
                Some(bytes.as_mut_ptr()),
                Some(&mut size),
            )
        };
        if status != ERROR_SUCCESS
            || kind.0 != REG_SZ.0
            || size as usize > bytes.len()
            || !(size as usize).is_multiple_of(2)
        {
            continue;
        }
        let units: Vec<u16> = bytes[..size as usize]
            .as_chunks::<2>()
            .0
            .iter()
            .map(|pair| u16::from_le_bytes([pair[0], pair[1]]))
            .collect();
        let end = units
            .iter()
            .position(|unit| *unit == 0)
            .unwrap_or(units.len());
        let value = String::from_utf16(&units[..end]).ok()?;
        if !value.trim().is_empty() {
            return Some(value);
        }
    }
    None
}

pub(super) fn wide(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

impl Drop for RegistryKey {
    fn drop(&mut self) {
        // SAFETY: Struktura vlastní pouze úspěšně otevřený registrový klíč.
        let _ = unsafe { RegCloseKey(self.0) };
    }
}
