use windows::core::PCWSTR;
use windows::Win32::Storage::FileSystem::{
    GetDiskFreeSpaceExW, GetDriveTypeW, GetLogicalDrives, GetVolumeInformationW,
};

use crate::disk_probe::enumerate_physical_disks;
use crate::{dir_walk, ntfs_compression, temp_sweep, SEPARATOR};

/// Validates a directory path handed to a snapshot export and returns it with
/// the extended-length prefix the find APIs need.
///
/// A directory path may legitimately contain spaces, but not wildcards:
/// `FindFirstFile` would expand them, while the managed enumeration treats the
/// name literally. The scan is bounded so a non-terminated pointer cannot run
/// off the caller's buffer.
pub(crate) unsafe fn rooted_extended_path(root: *const u16) -> Option<String> {
    if root.is_null() {
        return None;
    }
    let mut units: Vec<u16> = Vec::with_capacity(260);
    let mut index = 0usize;
    loop {
        let unit = *root.add(index);
        if unit == 0 {
            break;
        }
        if index >= 32_767 || unit < 0x20 || unit == 0x7f || unit == 0x2A || unit == 0x3F {
            return None;
        }
        units.push(unit);
        index += 1;
    }
    let raw = String::from_utf16(&units)
        .ok()?
        .replace('/', dir_walk::SEPARATOR.to_string().as_str());
    let mut path = raw
        .as_str()
        .trim_end_matches(dir_walk::SEPARATOR)
        .to_owned();
    if path.is_empty() {
        return None;
    }
    // Extended-length prefixes disable parsing, so the path must already be
    // absolute and normalised. Nothing rooted here can be relative.
    if !is_rooted_path(&path) {
        return None;
    }
    if !path.starts_with(dir_walk::EXTENDED_PREFIX) {
        path = format!("{}{}", dir_walk::EXTENDED_PREFIX, path);
    }
    Some(path)
}

/// Reports recursive directory usage as one UTF-8 row.
///
/// The managed size scan paid three metadata round trips per file: the
/// enumeration record, a reparse check and a length stat. `FindNextFileW`
/// already carries attributes and the 64-bit size, so this answers the whole
/// aggregate in one pass and never materialises the path list.
///
/// Row layout is `files\tbytes\tdirs\treparse\terrs\tdepth`. `-1` means no
/// verdict: a rejected root, a root that could not be inspected, or a walk the
/// caller asked to stop — in every case the caller keeps its own traversal,
/// which is also what reports the cancellation. `depth` counts directories
/// dropped by the depth cap, so a caller that needs an exact total must only
/// accept a row where it is zero.
///
/// # Safety
/// `root` must be a NUL-terminated UTF-16 path, `cancel` must be null or point
/// to a readable `i32`, and `buffer` must be null for a size query or point to
/// `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_directory_usage_utf8(
    root: *const u16,
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use std::fmt::Write;

    let Some(path) = rooted_extended_path(root) else {
        return -1;
    };
    let Some(usage) = dir_walk::walk(&path, cancel) else {
        // A cancelled walk and an uninspectable root share `-1`: the caller
        // falls back, and its own traversal answers the cancellation.
        return -1;
    };
    let mut row = String::new();
    let _ = writeln!(
        row,
        "{}\t{}\t{}\t{}\t{}\t{}",
        usage.files, usage.bytes, usage.dirs, usage.reparse, usage.errors, usage.depth_limited
    );
    let bytes = row.as_bytes();
    let needed = bytes.len().saturating_add(1);
    if buffer.is_null() || capacity < needed {
        return -(needed as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Sets or clears the NTFS compression state of every entry under `root`, which
/// is the pass `compact.exe /C|/U /S:"root" /I /Q "root\*"` makes one
/// `FSCTL_SET_COMPRESSION` at a time.
///
/// Row layout is `entries\tapplied\talready\tskipped\tfailed\tlastError`, ended
/// by `\n` and a NUL. `-1` means no verdict: a rejected or uninspectable root, a root
/// that is itself a link, a sweep the caller asked to stop, a tree the walk
/// refused to finish, or a buffer too small for the row. The caller keeps its
/// own answer in every one of those cases, which also keeps a partial sweep
/// from being reported as a completed one.
///
/// Unlike the snapshot queries this export has no sizing mode. A call that
/// cannot receive its answer must not run a mutation that then reports nothing,
/// so the capacity is checked before the first entry opens against
/// `MIN_ROW_CAPACITY`, which is a proven upper bound on the row.
///
/// # Safety
/// `root` must be a NUL-terminated UTF-16 path, `cancel` must be null or point
/// to a readable `i32`, and `buffer` must point to `capacity` writable bytes
/// with `capacity` at least `MIN_ROW_CAPACITY`.
#[no_mangle]
pub unsafe extern "C" fn spanky_set_ntfs_compression(
    root: *const u16,
    compress: i32,
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(path) = rooted_extended_path(root) else {
        return -1;
    };
    if buffer.is_null() || capacity < ntfs_compression::MIN_ROW_CAPACITY {
        return -1;
    }
    let Some(mut row) = ntfs_compression::set_tree(&path, compress != 0, cancel) else {
        return -1;
    };
    row.push('\n');
    let bytes = row.as_bytes();
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Sweeps the files below a user TEMP root as `SafeTempCleanupService.Scan`
/// does, in one enumeration pass that reads the attributes, the timestamp and
/// the length out of the record the find already returned.
///
/// Row layout is
/// `visited\teligible\tremoved\tskipped\tfailed\teligibleBytes\tremovedBytes\ttruncated`,
/// ended by `\n` and a NUL. `-1` means no verdict: a rejected or uninspectable
/// root, a root that is itself a link or a system directory, a sweep the caller
/// asked to stop, a tree this walk refused to descend, or a buffer too small for
/// the row. The caller keeps its own traversal for every one of those, so a
/// partial delete is never reported as the whole answer.
///
/// Like the compression sweep this export has no sizing mode, because `delete`
/// makes it a mutation: a call that cannot receive its answer must not remove
/// files and then report nothing. The capacity is therefore checked against
/// `temp_sweep::MIN_ROW_CAPACITY`, a proven upper bound on one row, before the
/// first directory opens.
///
/// # Safety
/// `root` must be a NUL-terminated UTF-16 path, `cancel` must be null or point to
/// a readable `i32`, and `buffer` must point to `capacity` writable bytes with
/// `capacity` at least `MIN_ROW_CAPACITY`.
#[no_mangle]
pub unsafe extern "C" fn spanky_sweep_temp_files_utf8(
    root: *const u16,
    delete: i32,
    min_age_ticks: i64,
    max_visited: i64,
    max_dirs: i64,
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(path) = rooted_extended_path(root) else {
        return -1;
    };
    if buffer.is_null() || capacity < temp_sweep::MIN_ROW_CAPACITY {
        return -1;
    }
    let Some(mut row) = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        temp_sweep::sweep(
            &path,
            delete != 0,
            min_age_ticks,
            max_visited,
            max_dirs,
            cancel,
        )
    }))
    .ok()
    .flatten() else {
        return -1;
    };
    row.push('\n');
    let bytes = row.as_bytes();
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// True for a drive-qualified or UNC path once separators are normalised.
pub(crate) fn is_rooted_path(path: &str) -> bool {
    let drive_root = path.len() >= 3
        && path.as_bytes()[0].is_ascii_alphabetic()
        && path.as_bytes()[1] == b':'
        && path.as_bytes()[2] == SEPARATOR as u8;
    // UNC: two leading separators followed by a non-separator server name.
    let unc = path.len() > 2
        && path.as_bytes()[0] == SEPARATOR as u8
        && path.as_bytes()[1] == SEPARATOR as u8
        && path.as_bytes()[2] != SEPARATOR as u8;
    drive_root || unc
}


#[no_mangle]
/// Returns ready fixed-drive capacity snapshots as UTF-8 records.
///
/// Each record is `ROOT\\tAVAILABLE_BYTES\\tTOTAL_BYTES\\n`.
/// A null buffer with zero capacity returns the required positive size as a
/// negative value. Invalid arguments or an unavailable snapshot return `-1`.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
pub unsafe extern "C" fn spanky_get_fixed_volume_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use std::fmt::Write;

    let mask = GetLogicalDrives();
    if mask == 0 {
        return -1;
    }

    let mut output = String::new();
    for index in 0..26u32 {
        if mask & (1u32 << index) == 0 {
            continue;
        }
        let letter = b'A' + index as u8;
        let root = [letter as u16, b':' as u16, b'\\' as u16, 0];
        let root_path = PCWSTR(root.as_ptr());
        if GetDriveTypeW(root_path) != 3 {
            continue;
        }
        let mut available = 0u64;
        let mut total = 0u64;
        if GetDiskFreeSpaceExW(root_path, Some(&mut available), Some(&mut total), None).is_err()
            || total == 0
            || available > total
        {
            continue;
        }
        let _ = writeln!(output, "{}:\t{}\t{}", letter as char, available, total);
    }

    if output.is_empty() {
        output.push('\n');
    }
    let bytes = output.as_bytes();
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() {
        if capacity != 0 {
            return -1;
        }
        return -(bytes.len() as isize);
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
}

#[no_mangle]
/// Returns physical disk records as UTF-8.
///
/// Each record is `INDEX\tMODEL\tBUS\tSTATUS\tBYTES\tFIRMWARE\tPNP\tPARTITION\n`.
/// The snapshot uses disk device interfaces and storage IOCTLs; volumes are not
/// used as a substitute. A missing native snapshot returns `-1`.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
pub unsafe extern "C" fn spanky_get_physical_disk_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let output = enumerate_physical_disks();
    if output.is_empty() {
        return -1;
    }
    let bytes = output.as_bytes();
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() {
        return if capacity == 0 {
            -(bytes.len() as isize)
        } else {
            -1
        };
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
}

#[no_mangle]
/// Returns fixed-drive metadata and capacity as UTF-8 records.
///
/// Each record is `ROOT\tFILESYSTEM\tLABEL\tAVAILABLE_BYTES\tTOTAL_BYTES\n`.
/// Text fields are sanitized so the tab-delimited ABI remains unambiguous.
/// This is read-only and does not mount, modify, or lock volumes.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
pub unsafe extern "C" fn spanky_get_fixed_volume_metadata_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use std::fmt::Write;

    let mask = GetLogicalDrives();
    if mask == 0 {
        return -1;
    }
    let mut output = String::new();
    for index in 0..26u32 {
        if mask & (1u32 << index) == 0 {
            continue;
        }
        let letter = b'A' + index as u8;
        let root = [letter as u16, b':' as u16, b'\\' as u16, 0];
        let root_path = PCWSTR(root.as_ptr());
        if GetDriveTypeW(root_path) != 3 {
            continue;
        }
        let mut available = 0u64;
        let mut total = 0u64;
        if GetDiskFreeSpaceExW(root_path, Some(&mut available), Some(&mut total), None).is_err()
            || total == 0
            || available > total
        {
            continue;
        }
        let mut label = [0u16; 261];
        let mut filesystem = [0u16; 261];
        if GetVolumeInformationW(
            root_path,
            Some(&mut label),
            None,
            None,
            None,
            Some(&mut filesystem),
        )
        .is_err()
        {
            continue;
        }
        let label_len = label.iter().position(|x| *x == 0).unwrap_or(label.len());
        let filesystem_len = filesystem
            .iter()
            .position(|x| *x == 0)
            .unwrap_or(filesystem.len());
        let clean = |value: &[u16]| -> String {
            String::from_utf16_lossy(value)
                .replace(['\t', '\r', '\n'], " ")
                .trim()
                .to_string()
        };
        let _ = writeln!(
            output,
            "{}:\t{}\t{}\t{}\t{}",
            letter as char,
            clean(&filesystem[..filesystem_len]),
            clean(&label[..label_len]),
            available,
            total
        );
    }
    if output.is_empty() {
        output.push('\n');
    }
    let bytes = output.as_bytes();
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() {
        if capacity != 0 {
            return -1;
        }
        return -(bytes.len() as isize);
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
}
