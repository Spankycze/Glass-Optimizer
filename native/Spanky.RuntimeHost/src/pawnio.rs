use std::fs;
use std::io;
use std::path::{Path, PathBuf};

use windows::core::PCWSTR;
use windows::Win32::Foundation::{CloseHandle, HANDLE};
use windows::Win32::Storage::FileSystem::{
    CreateFileW, FILE_ATTRIBUTE_NORMAL, FILE_FLAGS_AND_ATTRIBUTES, FILE_SHARE_READ,
    FILE_SHARE_WRITE, OPEN_EXISTING,
};
use windows::Win32::System::IO::DeviceIoControl;

use crate::paths;

const DEVICE_TYPE: u32 = 41_394 << 16;
const IOCTL_LOAD_BINARY: u32 = 0x821 << 2;
const IOCTL_EXECUTE: u32 = 0x841 << 2;
const FUNCTION_NAME_LENGTH: usize = 32;
const MAX_MODULE_BYTES: usize = 1024 * 1024;
const MAX_OUTPUT_CELLS: usize = 65_536;
const GENERIC_READ: u32 = 0x8000_0000;
const GENERIC_WRITE: u32 = 0x4000_0000;

pub struct PawnIo {
    handle: OwnedHandle,
}

impl PawnIo {
    pub fn load(module: &str) -> io::Result<Self> {
        Self::load_from_path(&module_path(module))
    }

    pub fn load_from_path(path: &Path) -> io::Result<Self> {
        let binary = fs::read(path)?;
        if binary.is_empty() || binary.len() > MAX_MODULE_BYTES {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                format!("Neplatná velikost PawnIO modulu: {}", path.display()),
            ));
        }
        let device: Vec<u16> = "\\\\?\\GLOBALROOT\\Device\\PawnIO"
            .encode_utf16()
            .chain(std::iter::once(0))
            .collect();
        // SAFETY: Cesta zařízení je null-terminated UTF-16 a ostatní argumenty neobsahují ukazatele.
        let handle = unsafe {
            CreateFileW(
                PCWSTR(device.as_ptr()),
                GENERIC_READ | GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                None,
                OPEN_EXISTING,
                FILE_FLAGS_AND_ATTRIBUTES(FILE_ATTRIBUTE_NORMAL.0),
                None,
            )
        }
        .map_err(|error| io::Error::from_raw_os_error(error.code().0))?;
        let handle = OwnedHandle(handle);
        // SAFETY: Handle patří této instanci a vstupní buffer zůstává platný po celé synchronní IOCTL operaci.
        unsafe {
            DeviceIoControl(
                handle.0,
                DEVICE_TYPE | IOCTL_LOAD_BINARY,
                Some(binary.as_ptr().cast()),
                binary.len() as u32,
                None,
                0,
                None,
                None,
            )
        }
        .map_err(|error| io::Error::from_raw_os_error(error.code().0))?;
        Ok(Self { handle })
    }

    pub fn execute(&self, name: &str, input: &[i64], output_cells: usize) -> io::Result<Vec<i64>> {
        validate_function(name)?;
        if input.len() > (u32::MAX as usize - FUNCTION_NAME_LENGTH) / 8
            || output_cells > MAX_OUTPUT_CELLS
        {
            return Err(io::Error::new(
                io::ErrorKind::InvalidInput,
                "PawnIO vstup nebo výstup překračuje podporovanou velikost",
            ));
        }

        let mut input_bytes = vec![0_u8; FUNCTION_NAME_LENGTH + input.len() * 8];
        input_bytes[..name.len()].copy_from_slice(name.as_bytes());
        for (cell, value) in input_bytes[FUNCTION_NAME_LENGTH..]
            .as_chunks_mut::<8>()
            .0
            .iter_mut()
            .zip(input)
        {
            cell.copy_from_slice(&value.to_le_bytes());
        }
        let mut output_bytes = vec![0_u8; output_cells * 8];
        let mut returned = 0_u32;
        // SAFETY: Oba buffery mají deklarované velikosti a zůstávají platné po celou synchronní IOCTL operaci.
        unsafe {
            DeviceIoControl(
                self.handle.0,
                DEVICE_TYPE | IOCTL_EXECUTE,
                Some(input_bytes.as_ptr().cast()),
                input_bytes.len() as u32,
                (!output_bytes.is_empty()).then_some(output_bytes.as_mut_ptr().cast()),
                output_bytes.len() as u32,
                Some(&mut returned),
                None,
            )
        }
        .map_err(|error| io::Error::from_raw_os_error(error.code().0))?;

        let returned = returned as usize;
        if returned > output_bytes.len() || !returned.is_multiple_of(8) {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                format!("PawnIO vrátil nekonzistentní délku výstupu: {returned} bajtů"),
            ));
        }
        if output_cells != 0 && returned != output_bytes.len() {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                format!(
                    "PawnIO funkce {name} vrátila {returned} bajtů místo {}",
                    output_bytes.len()
                ),
            ));
        }
        Ok(output_bytes[..returned]
            .as_chunks::<8>()
            .0
            .iter()
            .map(|cell| i64::from_le_bytes(*cell))
            .collect())
    }
}

fn module_path(module: &str) -> PathBuf {
    paths::executable_directory()
        .join("assets")
        .join("pawnio")
        .join("modules")
        .join(format!("{module}.bin"))
}

fn validate_function(name: &str) -> io::Result<()> {
    if name.is_empty()
        || name.len() >= FUNCTION_NAME_LENGTH
        || !name.bytes().all(|byte| byte.is_ascii_graphic())
    {
        return Err(io::Error::new(
            io::ErrorKind::InvalidInput,
            "Neplatný název PawnIO funkce",
        ));
    }
    Ok(())
}

struct OwnedHandle(HANDLE);

impl Drop for OwnedHandle {
    fn drop(&mut self) {
        if !self.0.is_invalid() {
            // SAFETY: Tato instance vlastní platný handle z CreateFileW a drop nastane jednou.
            let _ = unsafe { CloseHandle(self.0) };
        }
    }
}
