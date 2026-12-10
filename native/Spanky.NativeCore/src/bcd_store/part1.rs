use super::*;

pub(super) fn wide(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

pub(super) fn open(subkey: &str) -> Option<HKEY> {
    let name = wide(subkey);
    let mut key = HKEY::default();
    if unsafe {
        RegOpenKeyExW(
            HKEY_LOCAL_MACHINE,
            PCWSTR(name.as_ptr()),
            Some(0),
            KEY_READ,
            &mut key,
        )
    } != ERROR_SUCCESS
    {
        return None;
    }
    Some(key)
}

/// Opens below an already-held key instead of re-walking the path from the hive
/// root, which is both fewer kernel transitions and independent of the hive's
/// own name.
pub(super) fn open_below(parent: HKEY, subkey: &str) -> Option<HKEY> {
    let name = wide(subkey);
    let mut key = HKEY::default();
    if unsafe { RegOpenKeyExW(parent, PCWSTR(name.as_ptr()), Some(0), KEY_READ, &mut key) }
        != ERROR_SUCCESS
    {
        return None;
    }
    Some(key)
}

/// Every child name of `parent`, or `None` when the enumeration did not finish.
pub(super) fn children(parent: HKEY) -> Option<Vec<String>> {
    let mut names = Vec::new();
    let mut buffer = vec![0u16; NAME_UNITS];
    let mut index: u32 = 0;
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
            return Some(names);
        }
        if status == ERROR_MORE_DATA {
            let needed = (units as usize).saturating_add(1);
            if needed > 256 {
                return None;
            }
            buffer.resize(needed, 0);
            continue;
        }
        if status != ERROR_SUCCESS {
            return None;
        }
        let written = (units as usize).min(buffer.len());
        let end = buffer[..written]
            .iter()
            .position(|unit| *unit == 0)
            .unwrap_or(written);
        names.push(String::from_utf16_lossy(&buffer[..end]));
        index += 1;
        if names.len() > MAX_CHILDREN {
            return None;
        }
    }
}

/// The `Element` value of a key, as the type and the raw bytes it carries.
///
/// `Some(None)` means the value is genuinely not there, which is how a missing
/// element is distinguished from one that could not be read.
pub(super) fn read_value(key: HKEY, name: &str) -> Option<Option<(u32, Vec<u8>)>> {
    let wide_name = wide(name);
    let mut data = vec![0u8; 128];
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = 0u32;
    let mut status = ERROR_SUCCESS;
    for attempt in 0..3u32 {
        bytes = data.len() as u32;
        kind = REG_VALUE_TYPE::default();
        status = unsafe {
            RegQueryValueExW(
                key,
                PCWSTR(wide_name.as_ptr()),
                None,
                Some(&mut kind),
                Some(data.as_mut_ptr()),
                Some(&mut bytes),
            )
        };
        if status != ERROR_MORE_DATA {
            break;
        }
        let needed = (bytes as usize).saturating_add(1);
        if needed > 64 * 1024 || attempt == 2 {
            return None;
        }
        data.resize(needed, 0);
    }
    if status == ERROR_FILE_NOT_FOUND {
        return Some(None);
    }
    if status != ERROR_SUCCESS {
        return None;
    }
    let taken = (bytes as usize).min(data.len());
    data.truncate(taken);
    Some(Some((kind.0, data)))
}

pub(super) fn object_type(parent: HKEY, object: &str) -> Option<u32> {
    let key = open_below(parent, &format!("{object}\\Description"))?;
    let value = read_value(key, "Type");
    let _ = unsafe { RegCloseKey(key) };
    let (kind, data) = value??;
    if kind != KIND_DWORD || data.len() != 4 {
        return None;
    }
    Some(u32::from_le_bytes([data[0], data[1], data[2], data[3]]))
}

/// UTF-16 text with the terminating NULs removed, refusing an odd length.
pub(super) fn text_of(bytes: &[u8]) -> Option<String> {
    if !bytes.len().is_multiple_of(2) {
        return None;
    }
    let mut units: Vec<u16> = bytes
        .as_chunks::<2>()
        .0
        .iter()
        .map(|pair| u16::from_le_bytes([pair[0], pair[1]]))
        .collect();
    while units.last() == Some(&0) {
        units.pop();
    }
    Some(String::from_utf16_lossy(&units))
}
