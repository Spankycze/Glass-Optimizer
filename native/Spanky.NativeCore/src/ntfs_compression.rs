//! Per-entry NTFS compression sweep through `kernel32`.
//!
//! `compact.exe /C|/U /S:"root" /I /Q "root\*"` is not a volume operation: it
//! walks the tree and issues one `FSCTL_SET_COMPRESSION` per entry, ignoring
//! errors and leaving the picked root itself alone. The measured end state is
//! compression state 2 (`LZNT1`) on every file and every subdirectory under the
//! root, so this module answers the same pass without a child process.
//!
//! Three behaviours of the tool had to be measured before they could be
//! reproduced, because none of them is documented:
//!
//! * the reparse point of a junction is left exactly as it is: the tool does
//!   not compress the link and does not enter it. Measured on a tree where
//!   every other entry changed, the link kept its own `Compressed` bit clear
//!   and its target was never reachable from the sweep;
//! * a file that is only readable keeps its read-only attribute afterwards, yet
//!   an open that could set the state is refused while the attribute is set, so
//!   the attribute is lowered for the duration of one entry and restored after
//!   it, whatever the outcome was;
//! * entries deeper than the legacy path limit are skipped by the tool, while
//!   the extended prefix this sweep opens with reaches them. Compressing them
//!   is the one intended divergence and it is what the dialog promises.

use windows::core::PCWSTR;
use windows::Win32::Foundation::{CloseHandle, GetLastError, GENERIC_ALL, HANDLE};
use windows::Win32::Storage::FileSystem::{
    CreateFileW, FindClose, FindFirstFileW, FindNextFileW, GetFileAttributesW, SetFileAttributesW,
    COMPRESSION_FORMAT_LZNT1, COMPRESSION_FORMAT_NONE, FILE_ATTRIBUTE_COMPRESSED,
    FILE_ATTRIBUTE_DIRECTORY, FILE_ATTRIBUTE_READONLY, FILE_ATTRIBUTE_REPARSE_POINT,
    FILE_FLAGS_AND_ATTRIBUTES, FILE_FLAG_BACKUP_SEMANTICS, FILE_SHARE_DELETE, FILE_SHARE_READ,
    FILE_SHARE_WRITE, INVALID_FILE_ATTRIBUTES, OPEN_EXISTING, WIN32_FIND_DATAW,
};
use windows::Win32::System::Ioctl::FSCTL_SET_COMPRESSION;
use windows::Win32::System::IO::DeviceIoControl;

use crate::dir_walk::{
    as_pcwstr, encode, entry_name, is_dot_entry, join, pattern_for, EXTENDED_PREFIX, MAX_DEPTH,
};
use crate::event_log::win32_code;

/// What the compression filter accepts. `GENERIC_WRITE` and `FILE_WRITE_DATA`
/// are both refused with `ERROR_ACCESS_DENIED` at the control call, even for
/// the owner of an ordinary file, while `GENERIC_ALL` succeeds.
const COMPRESSION_ACCESS: u32 = GENERIC_ALL.0;

/// `MAXIMUM_ALLOWED`, spelled numerically because the crate keeps it behind a
/// feature this crate does not enable. A DACL that withholds `DELETE` or
/// `WRITE_DAC` would otherwise make the whole tree fall back to the tool.
const MAXIMUM_ALLOWED_ACCESS: u32 = 0x0200_0000;

/// Proven upper bound on one report row, so a caller can hand over a fixed
/// buffer and the export can refuse a small one before it changes anything:
/// six counters of at most twenty digits, five tabs, newline and NUL.
pub(crate) const MIN_ROW_CAPACITY: usize = 6 * 20 + 5 + 2;

/// Counters for one sweep. `already` is the idempotence the tool also has: an
/// entry whose record already carries the wanted compression attribute costs no
/// control call here, which is where the second pass gets cheaper than the tool.
/// `skipped` counts the reparse points the tool never touches either.
#[derive(Default)]
pub struct Sweep {
    pub entries: u64,
    pub applied: u64,
    pub already: u64,
    pub skipped: u64,
    pub failed: u64,
    pub last_error: u32,
}

impl Sweep {
    /// `entries\tapplied\talready\tskipped\tfailed\tlastError`, one line, no
    /// verdict text. Every field is a count the tool's pass also produces as an
    /// end state, so the managed side can log a shape it never had to parse.
    pub fn report(&self) -> String {
        format!(
            "{}\t{}\t{}\t{}\t{}\t{}",
            self.entries, self.applied, self.already, self.skipped, self.failed, self.last_error
        )
    }
}

/// Prefixes a path for the extended-length APIs unless it already is.
fn extended(path: &str) -> String {
    if path.starts_with(EXTENDED_PREFIX) {
        path.to_owned()
    } else {
        format!("{EXTENDED_PREFIX}{path}")
    }
}

/// Opens one ordinary entry. Directories need the backup semantic to open at
/// all; reparse points are never opened here, because the pass being reproduced
/// does not touch them.
fn open_entry(path: &str, is_dir: bool) -> Result<HANDLE, u32> {
    let wide = encode(&extended(path));
    let flags = if is_dir {
        FILE_FLAG_BACKUP_SEMANTICS
    } else {
        FILE_FLAGS_AND_ATTRIBUTES(0)
    };
    let share = FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE;
    for access in [COMPRESSION_ACCESS, MAXIMUM_ALLOWED_ACCESS] {
        if let Ok(handle) = unsafe {
            CreateFileW(
                PCWSTR(wide.as_ptr()),
                access,
                share,
                None,
                OPEN_EXISTING,
                flags,
                None,
            )
        } {
            return Ok(handle);
        }
    }
    Err(unsafe { GetLastError() }.0)
}

/// Sets the compression state through the same control call `compact.exe`
/// makes: a two-byte state in, nothing out, synchronous in the kernel.
fn set_state(path: &str, is_dir: bool, state: u16) -> Result<(), u32> {
    let handle = open_entry(path, is_dir)?;
    let mut returned = 0u32;
    let outcome = unsafe {
        DeviceIoControl(
            handle,
            FSCTL_SET_COMPRESSION,
            Some((&state as *const u16).cast()),
            std::mem::size_of::<u16>() as u32,
            None,
            0,
            Some(&mut returned),
            None,
        )
    };
    // The handle goes back before the outcome is examined, so no branch can
    // leave it behind in a sweep that may visit tens of thousands of entries.
    let _ = unsafe { CloseHandle(handle) };
    match outcome {
        Ok(()) => Ok(()),
        Err(error) => {
            // The binding hands back either a raw Win32 code or its 0x8007xxxx
            // projection; the report must carry one number for one failure.
            Err(win32_code(&error))
        }
    }
}

/// Lowers a read-only attribute for the duration of one entry and gives back
/// what was set, or `None` when there was nothing to restore.
fn allow_write(path: &str) -> Option<u32> {
    let extended_path = encode(&extended(path));
    let attrs = unsafe { GetFileAttributesW(as_pcwstr(&extended_path)) };
    if attrs == INVALID_FILE_ATTRIBUTES || attrs & FILE_ATTRIBUTE_READONLY.0 == 0 {
        return None;
    }
    let lowered = FILE_FLAGS_AND_ATTRIBUTES(attrs & !FILE_ATTRIBUTE_READONLY.0);
    if unsafe { SetFileAttributesW(as_pcwstr(&extended_path), lowered) }.is_err() {
        return None;
    }
    Some(attrs)
}

/// Puts the read-only attribute back on top of whatever the file system set
/// while the state changed, which is how the tool leaves `Compressed` in place.
fn restore_readonly(path: &str, original: u32) {
    let extended_path = encode(&extended(path));
    let current = unsafe { GetFileAttributesW(as_pcwstr(&extended_path)) };
    let base = if current == INVALID_FILE_ATTRIBUTES {
        original
    } else {
        current
    };
    let wanted = FILE_FLAGS_AND_ATTRIBUTES(base | FILE_ATTRIBUTE_READONLY.0);
    let _ = unsafe { SetFileAttributesW(as_pcwstr(&extended_path), wanted) };
}

/// Applies `compress` to every entry under `root`, leaving `root` itself alone
/// exactly as the tool's `root\*` pattern does. `None` is no verdict: an
/// uninspectable or linked root, a cancelled sweep, or a tree this walk stopped
/// descending, all of which the caller must answer with its own pass.
///
/// `cancel` is polled once per directory; a nonzero value aborts the sweep.
pub fn set_tree(root: &str, compress: bool, cancel: *const i32) -> Option<String> {
    let attrs = unsafe { GetFileAttributesW(as_pcwstr(&encode(root))) };
    if attrs == INVALID_FILE_ATTRIBUTES || attrs & FILE_ATTRIBUTE_REPARSE_POINT.0 != 0 {
        return None;
    }

    let state = if compress {
        COMPRESSION_FORMAT_LZNT1.0
    } else {
        COMPRESSION_FORMAT_NONE.0
    };
    let mut sweep = Sweep::default();
    let mut find = WIN32_FIND_DATAW::default();
    let mut stack: Vec<(String, usize)> = vec![(root.to_owned(), 0)];
    while let Some((dir, depth)) = stack.pop() {
        if !cancel.is_null() && unsafe { std::ptr::read_volatile(cancel) } != 0 {
            return None;
        }
        if depth >= MAX_DEPTH {
            // A sweep that stopped early would report success for work it never
            // did, so the whole tree goes back to the caller instead.
            return None;
        }
        let pattern = encode(&pattern_for(&dir));
        let Ok(handle) = (unsafe { FindFirstFileW(as_pcwstr(&pattern), &mut find) }) else {
            // The directory record itself was counted by its parent, so an
            // unreadable directory is a failure the tool would have skipped.
            sweep.failed += 1;
            sweep.last_error = unsafe { GetLastError() }.0;
            continue;
        };
        let mut first = true;
        loop {
            if first {
                first = false;
            } else if !is_dot_entry(&find.cFileName) {
                let flags = find.dwFileAttributes;
                let is_link = flags & FILE_ATTRIBUTE_REPARSE_POINT.0 != 0;
                let is_dir = flags & FILE_ATTRIBUTE_DIRECTORY.0 != 0;
                let path = join(&dir, &entry_name(&find.cFileName));
                sweep.entries += 1;
                let compressed = flags & FILE_ATTRIBUTE_COMPRESSED.0 != 0;
                if is_link {
                    // Neither compressed nor entered, exactly as the tool's own
                    // pass leaves it; the target is a different tree.
                    sweep.skipped += 1;
                } else if compressed == compress {
                    sweep.already += 1;
                } else {
                    let lowered = if flags & FILE_ATTRIBUTE_READONLY.0 != 0 {
                        allow_write(&path)
                    } else {
                        None
                    };
                    match set_state(&path, is_dir, state) {
                        Ok(()) => sweep.applied += 1,
                        Err(code) => {
                            sweep.failed += 1;
                            sweep.last_error = code;
                        }
                    }
                    if let Some(original) = lowered {
                        restore_readonly(&path, original);
                    }
                }
                if is_dir && !is_link {
                    stack.push((path, depth + 1));
                }
            }
            if unsafe { FindNextFileW(handle, &mut find) }.is_err() {
                break;
            }
        }
        let _ = unsafe { FindClose(handle) };
    }
    Some(sweep.report())
}
