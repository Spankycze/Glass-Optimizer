use super::*;

pub(super) fn is_ascii_whitespace_unit(unit: u16) -> bool {
    matches!(unit, 0x0009..=0x000D | 0x0020)
}

pub(super) fn is_blank(units: &[u16]) -> bool {
    units.is_empty() || units.iter().all(|&u| is_ascii_whitespace_unit(u))
}

pub(super) fn to_ascii_lower(unit: u16) -> u16 {
    if (b'A' as u16..=b'Z' as u16).contains(&unit) {
        unit + 32
    } else {
        unit
    }
}

pub(super) fn is_ascii_hex_digit(unit: u16) -> bool {
    (b'0' as u16..=b'9' as u16).contains(&unit)
        || (b'a' as u16..=b'f' as u16).contains(&unit)
        || (b'A' as u16..=b'F' as u16).contains(&unit)
}

/// Checks whether `file_name` is strictly 32 ASCII hex digits followed by `.json`
/// (ASCII case-insensitive), matching `fileName.Length == 37 &&
/// fileName.EndsWith(".json", OrdinalIgnoreCase) && Guid.TryParseExact(fileName[..32], "N", out _)`.
pub(crate) fn is_generated_guid_json_name(file_name: &[u16]) -> bool {
    const JSON_EXT: [u16; 5] = [
        b'.' as u16,
        b'j' as u16,
        b's' as u16,
        b'o' as u16,
        b'n' as u16,
    ];
    if file_name.len() != 37 {
        return false;
    }
    if !file_name[..32].iter().all(|&u| is_ascii_hex_digit(u)) {
        return false;
    }
    file_name[32..]
        .iter()
        .zip(JSON_EXT.iter())
        .all(|(&actual, &expected)| to_ascii_lower(actual) == expected)
}

/// Compares two UTF-16 path slices using ASCII ordinal case-folding.
///
/// Returns `Some(true)` on exact/ASCII-case-insensitive match, `Some(false)` when
/// lengths differ or any ASCII unit differs, and `None` only when two differing
/// non-ASCII code units are encountered (so the managed `OrdinalIgnoreCase` fallback
/// can decide without diverging on Unicode casing tables).
pub(crate) fn equal_path_ordinal_ignore_case(left: &[u16], right: &[u16]) -> Option<bool> {
    if left.len() != right.len() {
        return Some(false);
    }
    for (&a, &b) in left.iter().zip(right.iter()) {
        if a == b {
            continue;
        }
        if a < 0x0080 && b < 0x0080 {
            if to_ascii_lower(a) != to_ascii_lower(b) {
                return Some(false);
            }
        } else {
            return None;
        }
    }
    Some(true)
}

/// Trims a single trailing `\` from a normalized Windows full path unless it is a
/// drive root (`X:\`).
pub(crate) fn trim_ending_directory_separator(units: &[u16]) -> &[u16] {
    if units.len() == 3 && units[1] == COLON && units[2] == BACKSLASH {
        return units;
    }
    if units.last() == Some(&BACKSLASH) && units.len() > 1 {
        &units[..units.len() - 1]
    } else {
        units
    }
}

/// Splits a normalized Windows full path into `(parent, file_name)` matching
/// `Path.GetDirectoryName` and `Path.GetFileName`.
pub(crate) fn split_parent_and_file_name(full: &[u16]) -> Option<(&[u16], &[u16])> {
    let sep_pos = full.iter().rposition(|&u| u == BACKSLASH)?;
    let file_name = &full[sep_pos + 1..];
    let parent = if sep_pos == 2 && full.get(1) == Some(&COLON) {
        &full[..=sep_pos]
    } else {
        &full[..sep_pos]
    };
    Some((parent, file_name))
}

pub(super) fn get_full_path_name(input: &[u16]) -> Option<Vec<u16>> {
    if is_blank(input) || input.len() >= MAX_PATH_UNITS {
        return None;
    }
    let mut nul_input = Vec::with_capacity(input.len() + 1);
    nul_input.extend_from_slice(input);
    nul_input.push(0);

    let mut buffer = vec![0u16; 512];
    let needed = unsafe { GetFullPathNameW(PCWSTR(nul_input.as_ptr()), Some(&mut buffer), None) };
    if needed == 0 {
        return None;
    }
    let needed_usize = needed as usize;
    if needed_usize > MAX_PATH_UNITS {
        return None;
    }
    if needed_usize < buffer.len() {
        buffer.truncate(needed_usize);
        return Some(buffer);
    }

    // Buffer was too small: `needed` includes the terminating NUL.
    buffer.resize(needed_usize, 0);
    let written = unsafe { GetFullPathNameW(PCWSTR(nul_input.as_ptr()), Some(&mut buffer), None) };
    if written == 0 || (written as usize) >= buffer.len() {
        return None;
    }
    buffer.truncate(written as usize);
    Some(buffer)
}

pub(super) fn check_safe_root_units(root_units: &[u16]) -> i32 {
    if is_blank(root_units) || root_units.len() >= MAX_PATH_UNITS {
        return IPC_PATH_NO_VERDICT;
    }
    let mut nul_root = Vec::with_capacity(root_units.len() + 1);
    nul_root.extend_from_slice(root_units);
    nul_root.push(0);

    let attrs = unsafe { GetFileAttributesW(PCWSTR(nul_root.as_ptr())) };
    if attrs == INVALID_FILE_ATTRIBUTES {
        return IPC_ROOT_SAFE;
    }
    let is_dir = (attrs & FILE_ATTRIBUTE_DIRECTORY.0) != 0;
    let is_reparse = (attrs & FILE_ATTRIBUTE_REPARSE_POINT.0) != 0;
    if is_dir && is_reparse {
        IPC_ROOT_REPARSE_POINT
    } else {
        IPC_ROOT_SAFE
    }
}
