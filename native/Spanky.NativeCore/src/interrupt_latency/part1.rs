use super::*;

impl RegKeyGuard {
    pub(super) fn open_read(parent: HKEY, subkey: PCWSTR) -> Option<Self> {
        let mut handle = HKEY::default();
        // SAFETY: `subkey` is NUL-terminated UTF-16 and `handle` is writable out storage.
        let status = unsafe { RegOpenKeyExW(parent, subkey, Some(0), KEY_READ, &mut handle) };
        if status == ERROR_SUCCESS {
            Some(Self(handle))
        } else {
            None
        }
    }

    pub(super) fn raw(&self) -> HKEY {
        self.0
    }
}

impl Drop for RegKeyGuard {
    fn drop(&mut self) {
        if !self.0.is_invalid() {
            // SAFETY: Exclusively owns this HKEY and closes it once.
            unsafe {
                let _ = RegCloseKey(self.0);
            }
        }
    }
}

pub(super) fn read_dword(key: HKEY, name: PCWSTR) -> Option<i32> {
    let mut value = 0u32;
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = std::mem::size_of::<u32>() as u32;
    // SAFETY: `value` is 4-byte aligned writable storage matching `bytes`.
    let status = unsafe {
        RegQueryValueExW(
            key,
            name,
            None,
            Some(&mut kind),
            Some((&mut value as *mut u32).cast::<u8>()),
            Some(&mut bytes),
        )
    };
    if status == ERROR_SUCCESS && kind == REG_DWORD && bytes == std::mem::size_of::<u32>() as u32 {
        Some(value as i32)
    } else {
        None
    }
}

pub(super) fn format_binary_mask_hex(bytes: &[u8]) -> String {
    const HEX: &[u8; 16] = b"0123456789ABCDEF";
    let mut out = String::with_capacity(2 + bytes.len() * 2);
    out.push_str("0x");
    for &b in bytes.iter().rev() {
        out.push(HEX[(b >> 4) as usize] as char);
        out.push(HEX[(b & 0x0F) as usize] as char);
    }
    out
}

/// Reads the type and stored size of the affinity override, refusing the sizes
/// no caller could interpret.
pub(super) fn query_mask_shape(key: HKEY) -> Option<(REG_VALUE_TYPE, u32)> {
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = 0u32;
    // SAFETY: Querying value type and byte length with null data pointer.
    let status = unsafe {
        RegQueryValueExW(
            key,
            VAL_ASSIGNMENT_OVERRIDE,
            None,
            Some(&mut kind),
            None,
            Some(&mut bytes),
        )
    };
    if status != ERROR_SUCCESS || !mask_shape_is_usable(bytes) {
        return None;
    }
    Some((kind, bytes))
}

pub(super) fn mask_shape_is_usable(bytes: u32) -> bool {
    bytes != 0 && bytes <= MAX_MASK_BYTES
}

pub(super) fn binary_mask_text(data: &[u8], read_bytes: u32) -> Option<String> {
    let filled = (read_bytes as usize).min(data.len());
    if filled == 0 {
        return None;
    }
    Some(format_binary_mask_hex(&data[..filled]))
}

pub(super) fn text_mask_text(units: &[u16], read_bytes: u32) -> Option<String> {
    let filled = (read_bytes as usize / 2).min(units.len());
    let len = units[..filled]
        .iter()
        .position(|&unit| unit == 0)
        .unwrap_or(filled);
    let text = String::from_utf16_lossy(&units[..len]);
    if text.trim().is_empty() {
        return None;
    }
    Some(text)
}

pub(super) fn read_binary_mask(key: HKEY, bytes: u32) -> Option<(i32, String)> {
    let mut kind = REG_VALUE_TYPE::default();
    let mut data = vec![0u8; bytes as usize];
    let mut read_bytes = bytes;
    // SAFETY: `data` has length `read_bytes`.
    let status = unsafe {
        RegQueryValueExW(
            key,
            VAL_ASSIGNMENT_OVERRIDE,
            None,
            Some(&mut kind),
            Some(data.as_mut_ptr()),
            Some(&mut read_bytes),
        )
    };
    if status != ERROR_SUCCESS || kind != REG_BINARY {
        return None;
    }
    binary_mask_text(&data, read_bytes).map(|text| (1, text))
}

pub(super) fn read_text_mask(key: HKEY, bytes: u32) -> Option<(i32, String)> {
    let unit_count = (bytes as usize).div_ceil(2);
    let mut units = vec![0u16; unit_count];
    let mut kind = REG_VALUE_TYPE::default();
    let mut read_bytes = (unit_count * 2) as u32;
    // SAFETY: `units` is naturally aligned `Vec<u16>` matching `read_bytes`.
    let status = unsafe {
        RegQueryValueExW(
            key,
            VAL_ASSIGNMENT_OVERRIDE,
            None,
            Some(&mut kind),
            Some(units.as_mut_ptr().cast::<u8>()),
            Some(&mut read_bytes),
        )
    };
    if status != ERROR_SUCCESS || !is_text_value_kind(kind) {
        return None;
    }
    text_mask_text(&units, read_bytes).map(|text| (2, text))
}

pub(super) fn is_text_value_kind(kind: REG_VALUE_TYPE) -> bool {
    kind == REG_SZ || kind == REG_EXPAND_SZ
}

pub(super) fn read_qword_mask(key: HKEY) -> Option<(i32, String)> {
    let mut kind = REG_VALUE_TYPE::default();
    let mut value = 0u64;
    let mut read_bytes = 8u32;
    // SAFETY: `value` is 8-byte aligned writable storage matching `read_bytes`.
    let status = unsafe {
        RegQueryValueExW(
            key,
            VAL_ASSIGNMENT_OVERRIDE,
            None,
            Some(&mut kind),
            Some((&mut value as *mut u64).cast::<u8>()),
            Some(&mut read_bytes),
        )
    };
    if status != ERROR_SUCCESS || kind != REG_QWORD || read_bytes != 8 {
        return None;
    }
    Some((2, value.to_string()))
}

pub(super) fn read_assignment_mask(key: HKEY) -> Option<(i32, String)> {
    let (kind, bytes) = query_mask_shape(key)?;
    match kind {
        REG_BINARY => read_binary_mask(key, bytes),
        REG_SZ | REG_EXPAND_SZ => read_text_mask(key, bytes),
        REG_DWORD if bytes == 4 => {
            read_dword(key, VAL_ASSIGNMENT_OVERRIDE).map(|value| (2, value.to_string()))
        }
        REG_QWORD if bytes == 8 => read_qword_mask(key),
        _ => None,
    }
}

pub(super) fn build_wide_subkey(prefix: &str, middle_units: &[u16], suffix: &str) -> Vec<u16> {
    let mut wide = Vec::with_capacity(prefix.len() + middle_units.len() + suffix.len() + 1);
    wide.extend(prefix.encode_utf16());
    wide.extend_from_slice(middle_units);
    wide.extend(suffix.encode_utf16());
    wide.push(0);
    wide
}

pub(super) fn probe_instance_keys(instance_key: HKEY) -> (InterruptDeviceProbe, String) {
    let mut probe = InterruptDeviceProbe::default();
    let mut mask_text = String::new();

    if let Some(msi_key) = RegKeyGuard::open_read(instance_key, SUBKEY_MSI) {
        if let Some(msi_val) = read_dword(msi_key.raw(), VAL_MSI_SUPPORTED) {
            probe.has_msi = 1;
            probe.msi_supported = u8::from(msi_val != 0);
        }
    }

    if let Some(aff_key) = RegKeyGuard::open_read(instance_key, SUBKEY_AFFINITY) {
        if let Some(policy) = read_dword(aff_key.raw(), VAL_DEVICE_POLICY) {
            probe.has_device_policy = 1;
            probe.device_policy = policy;
        }
        if let Some((mask_kind, text)) = read_assignment_mask(aff_key.raw()) {
            probe.has_explicit_mask = 1;
            probe.mask_kind = mask_kind;
            mask_text = text;
        }
    }

    (probe, mask_text)
}

#[inline]
pub(super) unsafe fn write_out_usize(out: *mut usize, value: usize) {
    if !out.is_null() {
        *out = value;
    }
}
