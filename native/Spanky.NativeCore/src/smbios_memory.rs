use std::fmt::Write as _;

use windows::core::PCWSTR;
use windows::Win32::Foundation::ERROR_SUCCESS;
use windows::Win32::System::Registry::{
    RegCloseKey, RegOpenKeyExW, HKEY, HKEY_LOCAL_MACHINE, KEY_READ,
};
use windows::Win32::System::SystemInformation::{
    GetPhysicallyInstalledSystemMemory, GetSystemFirmwareTable, FIRMWARE_TABLE_PROVIDER,
};

use crate::{clean_field, read_registry_string};

fn smbios_string(table: &[u8], start: usize, index: u8) -> String {
    if index == 0 || start >= table.len() {
        return String::new();
    }
    let mut cursor = start;
    for _ in 1..index {
        let Some(end) = table[cursor..].iter().position(|&b| b == 0) else {
            return String::new();
        };
        cursor += end + 1;
        if cursor >= table.len() || table[cursor] == 0 {
            return String::new();
        }
    }
    let end = table[cursor..]
        .iter()
        .position(|&b| b == 0)
        .unwrap_or(table.len() - cursor);
    clean_field(String::from_utf8_lossy(&table[cursor..cursor + end]).into_owned())
}

fn smbios_record_strings(table: &[u8], formatted_end: usize) -> Option<(usize, usize)> {
    let mut end = formatted_end;
    if end + 1 < table.len() && table[end] == 0 && table[end + 1] == 0 {
        return Some((formatted_end, end));
    }
    while end + 1 < table.len() {
        if table[end] == 0 && table[end + 1] == 0 {
            return Some((formatted_end, end));
        }
        end += 1;
    }
    None
}

/// Raw SMBIOS structures without the firmware-table header, or None when the
/// provider is unavailable on this device.
fn raw_smbios_table() -> Option<Vec<u8>> {
    // The provider signature is a big-endian FOURCC: little-endian "RSMB" is a
    // different constant that the API rejects with a silent zero-length answer.
    const RSMB: u32 = u32::from_be_bytes(*b"RSMB");
    let required = unsafe { GetSystemFirmwareTable(FIRMWARE_TABLE_PROVIDER(RSMB), 0, None) };
    if required < 8 {
        return None;
    }
    let mut raw = vec![0u8; required as usize];
    if unsafe { GetSystemFirmwareTable(FIRMWARE_TABLE_PROVIDER(RSMB), 0, Some(&mut raw)) }
        != required
    {
        return None;
    }
    let table_len = u32::from_le_bytes([raw[4], raw[5], raw[6], raw[7]]) as usize;
    if raw.len() < 8 + table_len {
        return None;
    }
    Some(raw[8..8 + table_len].to_vec())
}

/// Reads one string from the kernel's SMBIOS registry mirror
/// (`HARDWARE\DESCRIPTION\System\BIOS`), which mirrors SMBIOS type-0/2 strings.
unsafe fn bios_registry_value(name: &str) -> Option<String> {
    const BIOS_KEY: &str = "HARDWARE\\DESCRIPTION\\System\\BIOS";
    let path: Vec<u16> = BIOS_KEY.encode_utf16().chain(std::iter::once(0)).collect();
    let value: Vec<u16> = name.encode_utf16().chain(std::iter::once(0)).collect();
    let mut key = HKEY::default();
    if RegOpenKeyExW(
        HKEY_LOCAL_MACHINE,
        PCWSTR(path.as_ptr()),
        Some(0),
        KEY_READ,
        &mut key,
    ) != ERROR_SUCCESS
    {
        return None;
    }
    let text = read_registry_string(key, PCWSTR(value.as_ptr()), false);
    let _ = RegCloseKey(key);
    let text = text?.replace(['\t', '\r', '\n'], " ");
    let text = text.trim();
    (!text.is_empty()).then(|| text.to_string())
}

fn installed_memory_bytes() -> Option<u64> {
    let mut kilobytes = 0u64;
    unsafe { GetPhysicallyInstalledSystemMemory(&mut kilobytes) }.ok()?;
    (kilobytes > 0).then_some(kilobytes.checked_mul(1024)?)
}

fn smbios_memory_inventory(table: &[u8]) -> Option<String> {
    let mut output = String::new();
    let mut offset = 0usize;
    while offset + 4 <= table.len() {
        let record_type = table[offset];
        let length = table[offset + 1] as usize;
        if length < 4 || offset + length > table.len() {
            return None;
        }
        let record = &table[offset..offset + length];
        let (strings_start, strings_end) = smbios_record_strings(table, offset + length)?;
        let next = strings_end + 2;
        if record_type == 2 && length > 5 {
            let maker = smbios_string(table, strings_start, record[4]);
            let product = smbios_string(table, strings_start, record[5]);
            let _ = writeln!(output, "B\t{maker}\t{product}");
        } else if record_type == 17 && length >= 0x1b {
            let size = u16::from_le_bytes([record[0x0c], record[0x0d]]);
            let capacity = if size == 0x7fff && length >= 0x20 {
                u32::from_le_bytes([record[0x1c], record[0x1d], record[0x1e], record[0x1f]]) as u64
                    * 1_048_576
            } else if size & 0x8000 != 0 {
                (size & 0x7fff) as u64 * 1024 * 1024
            } else {
                size as u64 * 1_048_576
            };
            if capacity > 0 {
                let speed = if length >= 0x17 {
                    u16::from_le_bytes([record[0x15], record[0x16]]) as u32
                } else {
                    0
                };
                let configured = if length >= 0x22 {
                    u16::from_le_bytes([record[0x20], record[0x21]]) as u32
                } else {
                    0
                };
                let kind = if length > 0x12 { record[0x12] } else { 0 };
                let manufacturer = if length > 0x17 {
                    smbios_string(table, strings_start, record[0x17])
                } else {
                    String::new()
                };
                let part = if length > 0x1a {
                    smbios_string(table, strings_start, record[0x1a])
                } else {
                    String::new()
                };
                let _ = writeln!(
                    output,
                    "R\t{capacity}\t{speed}\t{configured}\t{kind}\t{manufacturer}\t{part}"
                );
            }
        }
        if next >= table.len() {
            break;
        }
        offset = next;
        if record_type == 127 {
            break;
        }
    }
    Some(output)
}

/// Reads motherboard and installed DIMM identity from one raw SMBIOS snapshot.
/// Output is UTF-8 TSV: board rows `B\tmanufacturer\tproduct`, memory rows
/// `R\tcapacity\tspeed\tconfigured\ttype\tmanufacturer\tpart-number`.
///
/// # Safety
/// `buffer` must be null for a size query, or point to writable storage of `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_smbios_memory_inventory_utf8(
    buffer: *mut u8,
    capacity: u32,
) -> i32 {
    if !buffer.is_null() && capacity < 2 {
        return 0;
    }
    let mut text = raw_smbios_table()
        .and_then(|table| smbios_memory_inventory(&table))
        .unwrap_or_default();
    // Some devices expose no raw firmware-table provider at all (GetSystemFirmwareTable
    // fails with ERROR_INVALID_FUNCTION even elevated), while the kernel keeps the same
    // SMBIOS strings in a registry mirror that standard users can read.
    if !text.lines().any(|line| line.starts_with("B\t")) {
        if let (Some(maker), Some(model)) = (
            bios_registry_value("BaseBoardManufacturer"),
            bios_registry_value("BaseBoardProduct"),
        ) {
            let _ = writeln!(text, "B\t{maker}\t{model}");
        }
    }
    if !text.lines().any(|line| line.starts_with("R\t")) {
        if let Some(total) = installed_memory_bytes() {
            let _ = writeln!(text, "T\t{total}");
        }
    }
    if text.is_empty() {
        return 0;
    }
    let bytes = text.as_bytes();
    if buffer.is_null() && capacity == 0 {
        return -(bytes.len() as i32 + 1);
    }
    if buffer.is_null() {
        return 0;
    }
    // Too small reports the exact capacity instead of the zero that means "no
    // inventory", so a caller that guessed a size retries and keeps the answer.
    if bytes.len() + 1 > capacity as usize {
        return -(bytes.len() as i32 + 1);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as i32
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn smbios_memory_inventory_parses_board_and_dimms() {
        let mut table = Vec::new();

        // Type 2: Baseboard (length 8, manufacturer string #1, product string #2)
        table.extend_from_slice(&[2, 8, 0, 0, 1, 2, 0, 0]);
        table.extend_from_slice(b"ASUS\0ROG STRIX\0\0");

        // Type 17: 16 GB DDR5 DIMM (length 0x22)
        let mut dimm = [0u8; 0x22];
        dimm[0] = 17;
        dimm[1] = 0x22;
        dimm[0x0c..0x0e].copy_from_slice(&16384u16.to_le_bytes());
        dimm[0x12] = 34; // DDR5
        dimm[0x15..0x17].copy_from_slice(&6000u16.to_le_bytes());
        dimm[0x17] = 1; // manufacturer string #1
        dimm[0x1a] = 2; // part string #2
        dimm[0x20..0x22].copy_from_slice(&5600u16.to_le_bytes());
        table.extend_from_slice(&dimm);
        table.extend_from_slice(b"G.Skill\0F5-6000J30\0\0");

        // Type 127: End-of-Table
        table.extend_from_slice(&[127, 4, 0, 0, 0, 0]);

        let parsed = smbios_memory_inventory(&table).expect("valid synthetic SMBIOS table");
        assert_eq!(
            parsed,
            "B\tASUS\tROG STRIX\nR\t17179869184\t6000\t5600\t34\tG.Skill\tF5-6000J30\n"
        );
    }
}
