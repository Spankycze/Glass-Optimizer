use std::fs::File;
use std::io::{self, Read};

use windows::Win32::System::Threading::{GetActiveProcessorCount, ALL_PROCESSOR_GROUPS};

use crate::adaptive_power_types::AdaptivePowerRuntimeStatus;
use crate::paths;

use super::*;

#[derive(Clone, Debug)]
pub(crate) struct SystemIdentity {
    pub(crate) cpu_name: String,
    pub(crate) windows_build: i32,
}

impl SystemIdentity {
    pub(crate) fn read(functions: &Functions) -> io::Result<Self> {
        // SAFETY: Null output s nulovou kapacitou je definovaný size query.
        let required = unsafe { (functions.read_system_identity)(std::ptr::null_mut(), 0) };
        if required >= 0 || required == i32::MIN || required < -64 * 1024 {
            return Err(io::Error::other(
                "NativeCore nevrátil velikost system identity",
            ));
        }
        let capacity = required.unsigned_abs();
        if capacity > MAX_SNAPSHOT_BYTES as u32 {
            return Err(io::Error::other("System identity překračuje limit"));
        }
        let capacity = capacity as usize;
        let mut buffer = vec![0_u8; capacity];
        // SAFETY: buffer obsahuje capacity writable bajtů po celou dobu volání.
        let written =
            unsafe { (functions.read_system_identity)(buffer.as_mut_ptr(), capacity as u32) };
        if written < 0 || written as usize >= capacity {
            return Err(io::Error::other("NativeCore nezkopíroval system identity"));
        }
        let text = std::str::from_utf8(&buffer[..written as usize])
            .map_err(|_| io::Error::other("System identity není UTF-8"))?;
        parse_identity(text)
    }

    pub(crate) fn cpu_identity(&self, processors: i32) -> String {
        format!("{}|{processors}", self.cpu_name.trim().to_uppercase())
    }
}

/// The five tab-separated fields the native export writes, split from the FFI
/// call so the shape can be checked without a DLL.
pub(crate) fn parse_identity(text: &str) -> io::Result<SystemIdentity> {
    let fields: Vec<&str> = text.split('\t').collect();
    if fields.len() != 5
        || fields
            .iter()
            .any(|field| field.trim().is_empty() || field.contains(['\r', '\n', '\0']))
    {
        return Err(io::Error::other("System identity má neplatná pole"));
    }
    let windows_build = fields[1]
        .parse::<i32>()
        .map_err(|_| io::Error::other("Neplatný Windows build"))?;
    if windows_build <= 0 {
        return Err(io::Error::other("Neplatný Windows build"));
    }
    Ok(SystemIdentity {
        cpu_name: fields[4].to_owned(),
        windows_build,
    })
}

pub(crate) fn logical_processor_count() -> io::Result<i32> {
    // SAFETY: ALL_PROCESSOR_GROUPS je definovaná skupina; API nepřebírá ukazatele.
    let count = unsafe { GetActiveProcessorCount(ALL_PROCESSOR_GROUPS) };
    if count == 0 {
        return Err(io::Error::other("Windows nevrátil žádný aktivní procesor"));
    }
    i32::try_from(count).map_err(|_| io::Error::other("Přetékající počet procesorů"))
}

pub(crate) fn utf16(value: &str) -> Vec<u16> {
    value.encode_utf16().collect()
}

pub(crate) fn text_length(value: &[u16]) -> i32 {
    i32::try_from(value.len()).unwrap_or(i32::MAX)
}

pub(crate) fn invalid_data(message: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, message)
}

pub(crate) fn read_utf8_snapshot(
    mut invoke: impl FnMut(*mut u8, usize) -> isize,
) -> io::Result<String> {
    let mut capacity = 64 * 1024_usize;
    let mut buffer = vec![0_u8; capacity];
    let written = invoke(buffer.as_mut_ptr(), capacity);
    if written >= 0 {
        let written = written as usize;
        if written > capacity {
            return Err(invalid_data("NativeCore snapshot překračuje buffer"));
        }
        return String::from_utf8(buffer[..written].to_vec())
            .map_err(|_| invalid_data("NativeCore snapshot není UTF-8"));
    }
    let required = invoke(std::ptr::null_mut(), 0);
    if required >= 0 || required == -1 {
        return Err(io::Error::other("NativeCore snapshot není dostupná"));
    }
    capacity = required.unsigned_abs();
    if capacity == 0 {
        return Ok(String::new());
    }
    if capacity > MAX_SNAPSHOT_BYTES {
        return Err(invalid_data("NativeCore snapshot překračuje limit"));
    }
    buffer.resize(capacity, 0);
    let written = invoke(buffer.as_mut_ptr(), capacity);
    if written < 0 || written as usize > capacity {
        return Err(invalid_data("NativeCore snapshot nevrátila platná data"));
    }
    String::from_utf8(buffer[..written as usize].to_vec())
        .map_err(|_| invalid_data("NativeCore snapshot není UTF-8"))
}

pub(crate) fn names_equal(left: &str, right: &str) -> bool {
    left.eq_ignore_ascii_case(right)
        || left
            .chars()
            .flat_map(char::to_lowercase)
            .eq(right.chars().flat_map(char::to_lowercase))
}

pub(crate) fn read_runtime_temperature() -> Option<AdaptivePowerRuntimeStatus> {
    let file = File::open(paths::adaptive_power_runtime_path()).ok()?;
    let mut bytes = Vec::new();
    file.take(MAX_STORE_BYTES + 1)
        .read_to_end(&mut bytes)
        .ok()?;
    if bytes.len() as u64 > MAX_STORE_BYTES {
        return None;
    }
    serde_json::from_slice(&bytes).ok()
}
