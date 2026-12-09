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
    if !sweepable_root(root) {
        return None;
    }
    let state = compression_state(compress);
    let mut sweep = Sweep::default();
    let mut stack: Vec<(String, usize)> = vec![(root.to_owned(), 0)];
    while let Some((dir, depth)) = stack.pop() {
        if walk_stopped(cancel, depth) {
            return None;
        }
        list_entries(&dir, depth, state, compress, &mut sweep, &mut stack);
    }
    Some(sweep.report())
}

/// The root has to be an inspectable record that is not a link; anything else
/// is the caller's own pass, not this sweep's.
fn sweepable_root(root: &str) -> bool {
    let attrs = unsafe { GetFileAttributesW(as_pcwstr(&encode(root))) };
    attrs != INVALID_FILE_ATTRIBUTES && attrs & FILE_ATTRIBUTE_REPARSE_POINT.0 == 0
}

/// The state a sweep writes. The tool asks for nothing but these two.
fn compression_state(compress: bool) -> u16 {
    if compress {
        COMPRESSION_FORMAT_LZNT1.0
    } else {
        COMPRESSION_FORMAT_NONE.0
    }
}

/// True when the caller cancelled, or when the tree is deeper than the sweep
/// may descend. Either way the caller keeps its own pass: a sweep that stopped
/// early would report success for work it never did.
fn walk_stopped(cancel: *const i32, depth: usize) -> bool {
    if !cancel.is_null() && unsafe { std::ptr::read_volatile(cancel) } != 0 {
        return true;
    }
    depth >= MAX_DEPTH
}

/// One directory's entries: each entry's state is settled here, and its plain
/// subdirectories join the stack for the rest of the sweep.
fn list_entries(
    dir: &str,
    depth: usize,
    state: u16,
    compress: bool,
    sweep: &mut Sweep,
    stack: &mut Vec<(String, usize)>,
) {
    let pattern = encode(&pattern_for(dir));
    let mut find = WIN32_FIND_DATAW::default();
    let Ok(handle) = (unsafe { FindFirstFileW(as_pcwstr(&pattern), &mut find) }) else {
        // The directory record itself was counted by its parent, so an
        // unreadable directory is a failure the tool would have skipped.
        sweep.failed += 1;
        sweep.last_error = unsafe { GetLastError() }.0;
        return;
    };
    loop {
        if !is_dot_entry(&find.cFileName) {
            let path = join(dir, &entry_name(&find.cFileName));
            sweep_entry(sweep, &path, find.dwFileAttributes, state, compress);
            if is_subdirectory(find.dwFileAttributes) {
                stack.push((path, depth + 1));
            }
        }
        if unsafe { FindNextFileW(handle, &mut find) }.is_err() {
            break;
        }
    }
    let _ = unsafe { FindClose(handle) };
}

/// True for a directory the sweep may descend into: a plain directory, not a
/// link whose target belongs to a different tree.
fn is_subdirectory(flags: u32) -> bool {
    flags & FILE_ATTRIBUTE_REPARSE_POINT.0 == 0 && flags & FILE_ATTRIBUTE_DIRECTORY.0 != 0
}

/// Settles one entry: a link is skipped, an entry already in the wanted state
/// costs nothing, and anything else gets the state written with its read-only
/// attribute lowered for the duration of the change.
fn sweep_entry(sweep: &mut Sweep, path: &str, flags: u32, state: u16, compress: bool) {
    sweep.entries += 1;
    if flags & FILE_ATTRIBUTE_REPARSE_POINT.0 != 0 {
        // Neither compressed nor entered, exactly as the tool's own pass leaves
        // it; the target is a different tree.
        sweep.skipped += 1;
        return;
    }
    if (flags & FILE_ATTRIBUTE_COMPRESSED.0 != 0) == compress {
        sweep.already += 1;
        return;
    }
    let lowered = if flags & FILE_ATTRIBUTE_READONLY.0 != 0 {
        allow_write(path)
    } else {
        None
    };
    let is_dir = flags & FILE_ATTRIBUTE_DIRECTORY.0 != 0;
    match set_state(path, is_dir, state) {
        Ok(()) => sweep.applied += 1,
        Err(code) => {
            sweep.failed += 1;
            sweep.last_error = code;
        }
    }
    if let Some(original) = lowered {
        restore_readonly(path, original);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    /// A private directory under the system temp root, removed when the test
    /// ends. The sweep only ever touches what the test created.
    struct TempTree {
        root: std::path::PathBuf,
    }

    impl TempTree {
        fn new(label: &str) -> Self {
            let root = std::env::temp_dir()
                .join(format!("spanky-ntfs-sweep-{label}-{}", std::process::id()));
            let _ = std::fs::remove_dir_all(&root);
            std::fs::create_dir_all(&root).expect("dočasný adresář");
            Self { root }
        }

        fn file(&self, relative: &str, bytes: &[u8]) -> std::path::PathBuf {
            let path = self.root.join(relative);
            if let Some(parent) = path.parent() {
                std::fs::create_dir_all(parent).expect("rodičovský adresář");
            }
            std::fs::write(&path, bytes).expect("soubor");
            path
        }
    }

    impl Drop for TempTree {
        fn drop(&mut self) {
            let _ = std::fs::remove_dir_all(&self.root);
        }
    }

    #[test]
    fn the_sweep_writes_one_of_the_two_measured_states() {
        assert_eq!(compression_state(true), COMPRESSION_FORMAT_LZNT1.0);
        assert_eq!(compression_state(false), COMPRESSION_FORMAT_NONE.0);
    }

    #[test]
    fn only_a_plain_directory_is_descended_into() {
        let directory = FILE_ATTRIBUTE_DIRECTORY.0;
        let link = FILE_ATTRIBUTE_REPARSE_POINT.0;
        assert!(is_subdirectory(directory));
        assert!(
            !is_subdirectory(directory | link),
            "spoj nevede do jiného stromu"
        );
        assert!(!is_subdirectory(0), "soubor není adresář");
        assert!(!is_subdirectory(link));
    }

    #[test]
    fn a_cancelled_or_too_deep_walk_has_no_verdict() {
        let clear: i32 = 0;
        let cancelled: i32 = 1;
        assert!(!walk_stopped(std::ptr::null(), 0));
        assert!(!walk_stopped(&clear, MAX_DEPTH - 1));
        assert!(walk_stopped(&cancelled, 0));
        assert!(walk_stopped(std::ptr::null(), MAX_DEPTH));
    }

    #[test]
    fn an_uncompressed_tree_needs_no_change_and_reports_every_entry() {
        let tree = TempTree::new("already");
        tree.file("a.txt", b"12345");
        tree.file("sub/b.txt", b"123");
        let report = set_tree(&tree.root.to_string_lossy(), false, std::ptr::null())
            .expect("průchod stromem");
        // entries, applied, already, skipped, failed, lastError
        let fields: Vec<u64> = report
            .split('\t')
            .map(|field| field.parse().expect("čítač"))
            .collect();
        assert_eq!(fields.len(), 6, "{report}");
        // Two files and the subdirectory that holds one of them.
        assert_eq!(fields[0], 3, "celý strom se prošel: {report}");
        // Nothing in a fresh tree carries the compressed bit, so nothing is
        // written and no error is raised either way.
        assert_eq!(fields[1], 0, "{report}");
        assert_eq!(fields[2], 3, "{report}");
        assert_eq!(fields[4], 0, "{report}");
    }

    #[test]
    fn a_missing_root_and_a_cancelled_sweep_have_no_report() {
        let tree = TempTree::new("none");
        let missing = tree.root.join("never-created");
        assert!(set_tree(&missing.to_string_lossy(), false, std::ptr::null()).is_none());
        let cancelled: i32 = 1;
        assert!(set_tree(&tree.root.to_string_lossy(), false, &cancelled).is_none());
    }
}
