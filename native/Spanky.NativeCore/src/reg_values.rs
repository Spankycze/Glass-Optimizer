//! One-pass enumeration of every value under one registry key.
//!
//! Reading the same key managed costs a base-key open, a subkey open, a name
//! enumeration and then one more lookup per name — two opens plus roughly two
//! registry calls per entry. `RegEnumValueW` already hands back the name, the
//! type and the data of one value in a single call, so the whole key collapses
//! to one open plus one call per value, with no per-name second lookup and no
//! marshalled name list.

use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Foundation::{
    ERROR_FILE_NOT_FOUND, ERROR_MORE_DATA, ERROR_NO_MORE_ITEMS, ERROR_PATH_NOT_FOUND, ERROR_SUCCESS,
};
use windows::Win32::System::Registry::{
    RegCloseKey, RegEnumValueW, RegOpenKeyExW, RegQueryValueExW, HKEY, KEY_READ, KEY_WOW64_32KEY,
    KEY_WOW64_64KEY, REG_VALUE_TYPE,
};

/// Registry value names are limited to 16 383 characters, but real names are
/// short, so the enumeration starts with a small buffer and only grows when
/// `RegEnumValueW` reports `ERROR_MORE_DATA` for the name. Zeroing the legal
/// maximum on every call would cost more than the keys it reads.
const NAME_UNITS: usize = 512;

/// Upper bound the name buffer may grow to before the walk reports no verdict.
const MAX_NAME_UNITS: usize = 16_384;

/// Data buffer the enumeration starts with. Typical Run-key values are short,
/// so one buffer normally serves the whole key and only a larger value pays a
/// retry of the same index.
const INITIAL_DATA_BYTES: usize = 1024;

/// Largest number of values encoded before the walk reports no verdict, so a
/// pathological key cannot produce an unbounded snapshot.
const MAX_VALUES: u32 = 4096;

/// A targeted read names only the values its caller needs, but still has a hard
/// bound so a malformed request cannot turn into an unbounded registry walk.
const MAX_NAMED_VALUES: usize = 64;

/// Byte ceiling for the encoded rows, for the same reason.
const MAX_OUTPUT_BYTES: usize = 2 * 1024 * 1024;

const REG_SZ: u32 = 1;
const REG_EXPAND_SZ: u32 = 2;
const REG_DWORD: u32 = 4;
const REG_MULTI_SZ: u32 = 7;
const REG_QWORD: u32 = 11;

/// Encodes one optional text value as a table cell.
///
/// `-` means absent, `~` means present but empty, and `^` introduces an escape:
/// `^^`, `^I`, `^J`, `^M`, `^Z` stand for a caret, a tab, a newline, a carriage
/// return and a NUL. A value that begins with `-` or `~` after escaping is
/// prefixed with `^`, which stays unambiguous because an original caret was
/// already doubled.
pub fn cell(value: Option<String>) -> String {
    let Some(text) = value else {
        return "-".to_string();
    };
    let mut escaped = String::with_capacity(text.len() + 2);
    for ch in text.chars() {
        match ch {
            '^' => escaped.push_str("^^"),
            '\t' => escaped.push_str("^I"),
            '\n' => escaped.push_str("^J"),
            '\r' => escaped.push_str("^M"),
            '\u{0}' => escaped.push_str("^Z"),
            other => escaped.push(other),
        }
    }
    if escaped.is_empty() {
        return "~".to_string();
    }
    if escaped.starts_with(['-', '~']) {
        escaped.insert(0, '^');
    }
    escaped
}

/// Encodes raw bytes as `x`-prefixed lowercase hex. The caller decodes it only
/// for kinds documented as binary, so a string that happens to look like hex
/// cannot be misread.
fn hex(bytes: &[u8]) -> String {
    const DIGITS: &[u8; 16] = b"0123456789abcdef";
    let mut out = String::with_capacity(bytes.len() * 2 + 1);
    out.push('x');
    for byte in bytes {
        out.push(DIGITS[(byte >> 4) as usize] as char);
        out.push(DIGITS[(byte & 0x0f) as usize] as char);
    }
    out
}

/// Reads the UTF-16 units a registry call returned, dropping one terminating NUL.
fn units_of(data: &[u8], bytes: usize) -> Vec<u16> {
    let usable = bytes.min(data.len()) / 2;
    let mut units: Vec<u16> = data[..usable * 2]
        .as_chunks::<2>()
        .0
        .iter()
        .map(|pair| u16::from_le_bytes([pair[0], pair[1]]))
        .collect();
    if units.last() == Some(&0) {
        units.pop();
    }
    units
}

/// Splits MULTI_SZ data into elements, keeping the empty ones.
///
/// A value such as `PendingFileRenameOperations` stores rename pairs whose
/// second element is legitimately empty when the entry only deletes, so an
/// empty element carries meaning and cannot be filtered out. `units_of` already
/// removed the list terminator, which leaves every element followed by its own
/// NUL; the trailing empty piece that split produces is therefore an artifact
/// of the last element and is dropped, while interior empties stay.
fn multi_parts(data: &[u8], bytes: usize) -> Vec<String> {
    let units = units_of(data, bytes);
    if units.is_empty() || units == [0u16] {
        return Vec::new();
    }
    let mut parts: Vec<String> = units
        .split(|unit| *unit == 0)
        .map(String::from_utf16_lossy)
        .collect();
    parts.pop();
    parts
}

/// Encodes one value's data as a cell: text for string kinds, decimal for
/// integers, `x`-hex for binary and anything without a text form.
fn data_cell(kind: u32, data: &[u8], bytes: usize) -> String {
    let usable = bytes.min(data.len());
    match kind {
        REG_SZ | REG_EXPAND_SZ => cell(Some(String::from_utf16_lossy(&units_of(data, usable)))),
        REG_MULTI_SZ => {
            let parts = multi_parts(data, usable);
            if parts.is_empty() {
                return "~".to_string();
            }
            parts
                .iter()
                .map(|part| cell(Some(part.clone())))
                .collect::<Vec<String>>()
                .join("^Z")
        }
        REG_DWORD if usable >= 4 => cell(Some(
            u32::from_le_bytes([data[0], data[1], data[2], data[3]]).to_string(),
        )),
        REG_QWORD if usable >= 8 => cell(Some(
            u64::from_le_bytes(data[..8].try_into().unwrap_or([0; 8])).to_string(),
        )),
        _ if usable == 0 => "~".to_string(),
        _ => hex(&data[..usable]),
    }
}

/// Opens `subkey` under `hive` and encodes every value as a
/// `name\tkind\tdata` row, terminated by a newline. `view` selects the native
/// (0), 64-bit (1) or 32-bit (2) registry view.
///
/// `None` means no verdict: the key could not be opened, the enumeration
/// stopped early, or a limit was reached. A partial row set is never returned,
/// because a truncated startup list would look like the real one. An existing
/// key with no values returns an empty string, which the caller reads as
/// "nothing here" rather than "unknown".
pub fn read_key_rows(hive: HKEY, view: u32, subkey: &str) -> Option<String> {
    let sam = match view {
        0 => KEY_READ,
        1 => KEY_READ | KEY_WOW64_64KEY,
        2 => KEY_READ | KEY_WOW64_32KEY,
        _ => return None,
    };
    let wide: Vec<u16> = subkey.encode_utf16().chain(std::iter::once(0)).collect();
    let mut key = HKEY::default();
    if unsafe {
        RegOpenKeyExW(
            hive,
            windows::core::PCWSTR(wide.as_ptr()),
            Some(0),
            sam,
            &mut key,
        )
    } != ERROR_SUCCESS
    {
        return None;
    }

    let mut name = vec![0u16; NAME_UNITS];
    let mut data = vec![0u8; INITIAL_DATA_BYTES];
    let mut rows = String::new();
    let mut index: u32 = 0;
    let mut complete = true;

    loop {
        let mut name_units = name.len() as u32;
        let mut kind = 0u32;
        let mut data_bytes = data.len() as u32;
        let status = unsafe {
            RegEnumValueW(
                key,
                index,
                Some(PWSTR(name.as_mut_ptr())),
                &mut name_units,
                None,
                Some(&mut kind),
                Some(data.as_mut_ptr()),
                Some(&mut data_bytes),
            )
        };
        if status == ERROR_NO_MORE_ITEMS {
            break;
        }
        if status == ERROR_MORE_DATA {
            // The call reports a too-small name buffer and a too-small data
            // buffer with the same code and writes the required size into each
            // length, so both are grown and the index is retried. Growing only
            // the one that happened to overflow would loop on the other.
            let needed_name = (name_units as usize).saturating_add(1);
            let needed_data = (data_bytes as usize).saturating_add(1);
            if needed_name > MAX_NAME_UNITS || needed_data > MAX_OUTPUT_BYTES {
                complete = false;
                break;
            }
            if needed_name > name.len() {
                name.resize(needed_name, 0);
            }
            if needed_data > data.len() {
                data.resize(needed_data, 0);
            }
            continue;
        }
        if status != ERROR_SUCCESS {
            complete = false;
            break;
        }

        let written = (name_units as usize).min(name.len());
        let value_name = match name[..written].iter().position(|unit| *unit == 0) {
            Some(end) => String::from_utf16_lossy(&name[..end]),
            None => String::from_utf16_lossy(&name[..written]),
        };
        let _ = std::fmt::write(
            &mut rows,
            format_args!(
                "{}\t{}\t{}\n",
                cell(Some(value_name)),
                kind,
                data_cell(kind, &data, data_bytes as usize)
            ),
        );
        index += 1;
        if index >= MAX_VALUES || rows.len() > MAX_OUTPUT_BYTES {
            complete = false;
            break;
        }
    }

    let _ = unsafe { RegCloseKey(key) };
    complete.then_some(rows)
}

/// Opens `subkey` and reads the single value named `name`.
///
/// A present value returns the `kind\tdata` row the whole-key enumeration
/// produces; a name the opened key does not carry returns `-`. Those two answers
/// are deliberately different: a policy that restores a deleted setting has to
/// know the value is genuinely gone, and it must stay silent when the key itself
/// could not be opened, which is reported as `None` — no verdict — along with an
/// unreadable or self-contradictory value.
///
/// The managed reader reaches the same answer through a base-key open, a value
/// lookup, a full enumeration of the value names merely to prove the value is
/// there, and a separate kind query. On a key such as `CurrentControlSet\Control`
/// that is dozens of `RegEnumValueW` calls to answer one question, while
/// `RegQueryValueExW` hands back the type and the data in a single call.
fn query_value(key: HKEY, name: &str) -> Option<String> {
    if name.contains('\0') {
        return None;
    }
    let wide_name: Vec<u16> = name.encode_utf16().chain(std::iter::once(0)).collect();
    let mut data = vec![0u8; INITIAL_DATA_BYTES];
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = 0u32;
    let mut status = ERROR_SUCCESS;
    // A too-small buffer is reported with the exact size required, so one retry
    // after growing covers any legal value; more than that means the data changed
    // underneath the read and no row can be trusted.
    for attempt in 0..3u32 {
        bytes = data.len() as u32;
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
        if needed > MAX_OUTPUT_BYTES || attempt == 2 {
            return None;
        }
        data.resize(needed, 0);
    }

    if status == ERROR_FILE_NOT_FOUND {
        return Some("-\n".to_string());
    }
    if status != ERROR_SUCCESS {
        return None;
    }
    let taken = (bytes as usize).min(data.len());
    let kind = kind.0;
    // Text is stored in UTF-16 units and the fixed-width kinds have one legal
    // size, so a length that contradicts the reported type means the value
    // cannot be represented in a row without guessing.
    let coherent = match kind {
        REG_SZ | REG_EXPAND_SZ | REG_MULTI_SZ => taken.is_multiple_of(2),
        REG_DWORD => taken == 4,
        REG_QWORD => taken == 8,
        _ => true,
    };
    if !coherent {
        return None;
    }
    let mut row = String::with_capacity(24);
    let _ = std::fmt::write(
        &mut row,
        format_args!("{}\t{}\n", kind, data_cell(kind, &data, taken)),
    );
    Some(row)
}

pub fn read_value_row(hive: HKEY, view: u32, subkey: &str, name: &str) -> Option<String> {
    let sam = match view {
        0 => KEY_READ,
        1 => KEY_READ | KEY_WOW64_64KEY,
        2 => KEY_READ | KEY_WOW64_32KEY,
        _ => return None,
    };
    if subkey.is_empty() || subkey.contains('\0') || name.contains('\0') {
        return None;
    }
    let wide_key: Vec<u16> = subkey.encode_utf16().chain(std::iter::once(0)).collect();
    let mut key = HKEY::default();
    if unsafe { RegOpenKeyExW(hive, PCWSTR(wide_key.as_ptr()), Some(0), sam, &mut key) }
        != ERROR_SUCCESS
    {
        return None;
    }
    let row = query_value(key, name);
    let _ = unsafe { RegCloseKey(key) };
    row
}

/// Reads only the named values under one key, preserving request order.
///
/// The first row is `present\t1` or `absent\t0`; a missing key is a confirmed
/// absence, while an access error is `None`. Present keys then carry one
/// `kind\tdata` row per requested name, with `-` proving a missing value.
pub fn read_value_rows(hive: HKEY, view: u32, subkey: &str, names: &[String]) -> Option<String> {
    if names.is_empty()
        || names.len() > MAX_NAMED_VALUES
        || subkey.is_empty()
        || subkey.contains('\0')
        || names.iter().any(|name| name.contains('\0'))
    {
        return None;
    }
    let sam = match view {
        0 => KEY_READ,
        1 => KEY_READ | KEY_WOW64_64KEY,
        2 => KEY_READ | KEY_WOW64_32KEY,
        _ => return None,
    };
    let wide_key: Vec<u16> = subkey.encode_utf16().chain(std::iter::once(0)).collect();
    let mut key = HKEY::default();
    let status = unsafe { RegOpenKeyExW(hive, PCWSTR(wide_key.as_ptr()), Some(0), sam, &mut key) };
    if status == ERROR_FILE_NOT_FOUND || status == ERROR_PATH_NOT_FOUND {
        return Some(format!("absent\t{}\n", names.len()));
    }
    if status != ERROR_SUCCESS {
        return None;
    }

    let result = (|| {
        let mut rows = String::with_capacity(24);
        let _ = std::fmt::write(&mut rows, format_args!("present\t{}\n", names.len()));
        for name in names {
            rows.push_str(&query_value(key, name)?);
            if rows.len() > MAX_OUTPUT_BYTES {
                return None;
            }
        }
        Some(rows)
    })();
    let _ = unsafe { RegCloseKey(key) };
    result
}
