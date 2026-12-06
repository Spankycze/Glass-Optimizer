use std::fmt::Write as _;
use std::ptr::null_mut;

use windows::Win32::Foundation::{
    LocalFree, ERROR_MORE_DATA, ERROR_NO_MORE_ITEMS, HLOCAL,
};
use windows::Win32::System::Power::{
    PowerDeleteScheme, PowerDuplicateScheme, PowerEnumerate, PowerGetActiveScheme,
    PowerReadACValueIndex, PowerReadFriendlyName, PowerSetActiveScheme, PowerWriteACValueIndex,
    ACCESS_SCHEME,
};

use crate::{clean_field, power_alias, Guid};

/// Reads an AC power-setting index for a scheme without modifying it.
///
/// # Safety
/// Each non-null pointer must remain valid, aligned, and readable or writable
/// for the duration of this call.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_ac_power_value_index(
    scheme: *const Guid,
    subgroup: *const Guid,
    setting: *const Guid,
    value: *mut u32,
) -> i32 {
    if scheme.is_null() || subgroup.is_null() || setting.is_null() || value.is_null() {
        return 87;
    }
    PowerReadACValueIndex(
        None,
        Some(scheme.cast()),
        Some(subgroup.cast()),
        Some(setting.cast()),
        value,
    )
    .0 as i32
}

/// Reads the current Windows power-scheme GUID into the caller-provided output.
///
/// # Safety
/// `out_guid` must point to a writable, properly aligned `Guid` for the duration
/// of this call. It may be null, in which case the function returns error 87.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_active_power_scheme(out_guid: *mut Guid) -> i32 {
    if out_guid.is_null() {
        return 87;
    }
    let mut active: *mut windows::core::GUID = null_mut();
    let result = PowerGetActiveScheme(None, &mut active);
    if result.0 != 0 || active.is_null() {
        return result.0 as i32;
    }
    *out_guid = *(active as *const Guid);
    let _ = LocalFree(Some(HLOCAL(active.cast())));
    0
}

unsafe fn read_power_friendly_name(guid: &Guid) -> Option<String> {
    let raw_guid: *const windows::core::GUID = (guid as *const Guid).cast();
    let mut name = vec![0u16; 512];
    let mut bytes = (name.len() * 2) as u32;
    let mut result = PowerReadFriendlyName(
        None,
        Some(raw_guid),
        None,
        None,
        Some(name.as_mut_ptr().cast()),
        &mut bytes,
    );
    if result == ERROR_MORE_DATA {
        let required = bytes as usize;
        if required == 0 || required > 64 * 1024 || !required.is_multiple_of(2) {
            return None;
        }
        name.resize(required / 2, 0);
        bytes = required as u32;
        result = PowerReadFriendlyName(
            None,
            Some(raw_guid),
            None,
            None,
            Some(name.as_mut_ptr().cast()),
            &mut bytes,
        );
    }
    if result.0 != 0
        || bytes == 0
        || bytes as usize > name.len() * 2
        || !bytes.is_multiple_of(2)
    {
        return None;
    }
    let wide = std::slice::from_raw_parts(name.as_ptr(), bytes as usize / 2);
    let end = wide.iter().position(|&unit| unit == 0).unwrap_or(wide.len());
    Some(String::from_utf16_lossy(&wide[..end]))
}

fn write_guid_lowercase(output: &mut String, guid: &Guid) {
    let _ = write!(
        output,
        "{:08x}-{:04x}-{:04x}-{:02x}{:02x}-{:02x}{:02x}{:02x}{:02x}{:02x}{:02x}",
        guid.data1,
        guid.data2,
        guid.data3,
        guid.data4[0],
        guid.data4[1],
        guid.data4[2],
        guid.data4[3],
        guid.data4[4],
        guid.data4[5],
        guid.data4[6],
        guid.data4[7],
    );
}

/// Reads the friendly name of the active power scheme as one UTF-8 line.
///
/// The managed reader needs the GUID, a `LocalFree` and a byte array to produce
/// the same string; this answers in one transition with a bounded first read
/// and grows only when Windows reports more data. It reads only the active
/// scheme, because enumerating every installed scheme would cost more than it
/// saves. `-1` means no verdict, including an empty name, so the caller keeps
/// its GUID-formatted fallback.
///
/// # Safety
/// `buffer` must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_active_power_scheme_name_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let mut active = Guid {
        data1: 0,
        data2: 0,
        data3: 0,
        data4: [0; 8],
    };
    if spanky_get_active_power_scheme(&mut active) != 0 {
        return -1;
    }
    let Some(raw_name) = read_power_friendly_name(&active) else {
        return -1;
    };
    let text = clean_field(raw_name.trim().to_owned());
    if text.is_empty() || text.contains('\t') || text.contains('\n') {
        return -1;
    }
    let bytes = text.as_bytes();
    let needed = bytes.len().saturating_add(1);
    if buffer.is_null() || capacity < needed {
        return -(needed as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Enumerates all installed Windows power schemes as UTF-8 TSV rows:
/// `<guid>\t<active:0|1>\t<friendly-name>\n`.
///
/// # Safety
/// `buffer` is null for sizing or writable for `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_power_scheme_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let mut output = String::new();
    let mut index = 0u32;
    let mut active = Guid {
        data1: 0,
        data2: 0,
        data3: 0,
        data4: [0; 8],
    };
    if spanky_get_active_power_scheme(&mut active) != 0 {
        return -1;
    }
    loop {
        let mut raw = [0u8; 16];
        let mut size = raw.len() as u32;
        let status = PowerEnumerate(
            None,
            None,
            None,
            ACCESS_SCHEME,
            index,
            Some(raw.as_mut_ptr()),
            &mut size,
        );
        if status == ERROR_NO_MORE_ITEMS {
            break;
        }
        if status.0 != 0 || size != 16 {
            return -1;
        }
        let guid = std::ptr::read_unaligned(raw.as_ptr().cast::<Guid>());
        let Some(raw_name) = read_power_friendly_name(&guid) else {
            return -1;
        };
        let name = clean_field(raw_name);
        let active_flag = u8::from(
            guid.data1 == active.data1
                && guid.data2 == active.data2
                && guid.data3 == active.data3
                && guid.data4 == active.data4,
        );
        write_guid_lowercase(&mut output, &guid);
        let _ = writeln!(output, "\t{active_flag}\t{name}");
        index += 1;
        if index > 4096 {
            return -1;
        }
    }
    let bytes = output.as_bytes();
    let required = bytes.len().saturating_add(1);
    if required > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Requests activation of the supplied Windows power scheme.
///
/// # Safety
/// `guid` must point to a readable, properly aligned, initialized `Guid`
/// for the duration of the call. Null is rejected with error 87.
#[no_mangle]
pub unsafe extern "C" fn spanky_set_active_power_scheme(guid: *const Guid) -> i32 {
    if guid.is_null() {
        return 87;
    }
    PowerSetActiveScheme(None, Some(guid.cast())).0 as i32
}

/// Writes the AC value index of one setting in one scheme, which is exactly what
/// `powercfg /setacvalueindex` does.
///
/// The tool accepts the alias `SCHEME_CURRENT`; this API does not, so the caller
/// resolves the alias to a scheme GUID first. Returns `0` on success and the
/// HRESULT otherwise, matching `spanky_set_active_power_scheme`.
///
/// # Safety
/// Every non-null pointer must stay valid, aligned and readable for the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_write_ac_power_value_index(
    scheme: *const Guid,
    subgroup: *const Guid,
    setting: *const Guid,
    value: u32,
) -> i32 {
    if scheme.is_null() || subgroup.is_null() || setting.is_null() {
        return 87;
    }
    PowerWriteACValueIndex(
        None,
        scheme.cast(),
        Some(subgroup.cast()),
        Some(setting.cast()),
        value,
    )
    .0 as i32
}

/// Duplicates a power scheme and stores the new scheme GUID in `out_guid`, the
/// equivalent of `powercfg /duplicatescheme`. A created scheme is inert until it
/// is activated, so the caller's own rollback still applies.
///
/// # Safety
/// `source` and `out_guid` must point to readable/writable aligned `Guid` values
/// for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_duplicate_power_scheme(
    source: *const Guid,
    out_guid: *mut Guid,
) -> i32 {
    if source.is_null() || out_guid.is_null() {
        return 87;
    }
    let mut created: *mut windows::core::GUID = null_mut();
    let code = PowerDuplicateScheme(None, source.cast(), &mut created).0 as i32;
    if code != 0 {
        return code;
    }
    if created.is_null() {
        return 87;
    }
    *out_guid = *(created as *const Guid);
    // The API allocates the identifier it hands back, the same way
    // `PowerGetActiveScheme` does.
    let _ = LocalFree(Some(HLOCAL(created.cast())));
    0
}

/// Deletes a non-active power scheme, the equivalent of `powercfg /delete`.
/// Windows refuses to remove the active scheme, so a caller that wants the
/// current plan gone has to activate another one first.
///
/// # Safety
/// `guid` must point to a readable, aligned, initialized `Guid` for the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_delete_power_scheme(guid: *const Guid) -> i32 {
    if guid.is_null() {
        return 87;
    }
    PowerDeleteScheme(None, guid.cast()).0 as i32
}

/// The `powercfg /aliases` table as rows, `SYMBOL\tguid\n` per line. The
/// symbols are compiled into the tool and exist in no registry key, so this is
/// the whole of what the child process prints, without one.
///
/// Returns the number of bytes written including the terminating NUL; a null
/// `buffer` or `capacity == 0` asks for the required capacity, and a capacity
/// below it is returned negated.
///
/// # Safety
/// `buffer`, when non-null, must be writable for `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_power_alias_rows_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let text = power_alias::rows();
    let bytes = text.as_bytes();
    let required = bytes.len().saturating_add(1);
    if required > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity == 0 {
        return required as isize;
    }
    if capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn write_guid_lowercase_matches_canonical_windows_scheme_guid() {
        let balanced = Guid {
            data1: 0x381b_4222,
            data2: 0xf694,
            data3: 0x41f0,
            data4: [0x96, 0x85, 0xff, 0x5b, 0xb2, 0x60, 0xdf, 0x2e],
        };
        let mut out = String::new();
        write_guid_lowercase(&mut out, &balanced);
        assert_eq!(out, "381b4222-f694-41f0-9685-ff5bb260df2e");
    }
}
