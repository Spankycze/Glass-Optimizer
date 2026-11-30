//! One-pass temporary-file sweep through `kernel32`, the traversal that
//! `SafeTempCleanupService.Scan` performs entry by entry.
//!
//! The managed sweep asks the file system the same questions three times per
//! entry: the enumeration hands back a path, `File.GetAttributes` opens it again
//! for the flags and `FileInfo` opens it once more for the timestamp and length,
//! although the record `FindNextFileW` already returned carries all three. This
//! pass decides from that record, so a preview of the whole user TEMP costs one
//! enumeration per directory instead of a metadata round trip per file. It opens
//! that enumeration with `FindExInfoBasic` and `FIND_FIRST_EX_LARGE_FETCH`, which
//! is what the managed enumerator uses: the standard level additionally builds a
//! short name for every entry.
//!
//! The policy is the managed one, applied in the managed order so both engines
//! report the same counters:
//!
//! * an entry whose record carries a reparse point or the system bit is skipped,
//!   and a directory holding one is never descended;
//! * a directory named by [`crate::protected_names::cache_directory_is_protected`]
//!   is skipped, which also spares its whole subtree because it is not pushed;
//! * a read-only file, or one written after the cutoff, is skipped;
//! * in the deleting pass the entry is re-read before the remove, because it may
//!   have been replaced, re-locked or turned into a link since the enumeration,
//!   and a remove is only counted once the path is verifiably gone.
//!
//! Two managed behaviours are answered by declining rather than approximating.
//! The per-entry scope test is safe to drop because every entry this pass yields
//! is a name appended to a directory it reached from the validated root, so it
//! cannot leave that scope; and a tree deeper than [`MAX_DEPTH`] returns no
//! verdict at all, because counts from a walk that stopped descending would be
//! too low to report.

use windows::Win32::Foundation::FILETIME;
use windows::Win32::Storage::FileSystem::{
    DeleteFileW, FindClose, FindExInfoBasic, FindExSearchNameMatch, FindFirstFileExW,
    FindNextFileW, GetFileAttributesExW, GetFileAttributesW, GetFileExInfoStandard,
    FILE_ATTRIBUTE_DIRECTORY, FILE_ATTRIBUTE_READONLY, FILE_ATTRIBUTE_REPARSE_POINT,
    FILE_ATTRIBUTE_SYSTEM, FIND_FIRST_EX_LARGE_FETCH, INVALID_FILE_ATTRIBUTES,
    WIN32_FILE_ATTRIBUTE_DATA, WIN32_FIND_DATAW,
};

use crate::dir_walk::{
    as_pcwstr, encode, entry_name, entry_units, is_dot_entry, join, pattern_for, MAX_DEPTH,
};
use crate::protected_names::cache_directory_is_protected;

/// Proven upper bound on one report row: eight counters of at most twenty
/// digits, seven tabs, newline and NUL. A mutating export must not carry a
/// sizing mode, so the caller hands this over up front.
pub(crate) const MIN_ROW_CAPACITY: usize = 8 * 20 + 7 + 2;

/// FILETIME units of 100 ns between 1601-01-01 and the Unix epoch, which is how
/// a system clock becomes the timestamps a find record carries.
const WINDOWS_EPOCH_OFFSET_100NS: u64 = 116_444_736_000_000_000;

/// The two bits the managed guard treats as unsafe. Hidden is deliberately
/// absent: an ordinary hidden temporary file is exactly what the sweep removes.
const REPARSE_OR_SYSTEM: u32 = FILE_ATTRIBUTE_REPARSE_POINT.0 | FILE_ATTRIBUTE_SYSTEM.0;

/// Counters for one sweep, in the order the managed report publishes them.
#[derive(Default)]
pub struct Sweep {
    pub visited: u64,
    pub eligible: u64,
    pub removed: u64,
    pub skipped: u64,
    pub failed: u64,
    pub eligible_bytes: u64,
    pub removed_bytes: u64,
    pub truncated: bool,
}

impl Sweep {
    /// `visited\teligible\tremoved\tskipped\tfailed\teligibleBytes\tremovedBytes
    /// \ttruncated`, one line. `truncated` is `1` when a cap stopped the pass,
    /// which is the answer the managed report's `Truncated` field carries.
    pub fn report(&self) -> String {
        format!(
            "{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}",
            self.visited,
            self.eligible,
            self.removed,
            self.skipped,
            self.failed,
            self.eligible_bytes,
            self.removed_bytes,
            u64::from(self.truncated)
        )
    }
}

/// Windows FILETIME of the present instant, taken from the same clock the find
/// records report.
fn now_filetime() -> u64 {
    let since_unix = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .unwrap_or_default();
    WINDOWS_EPOCH_OFFSET_100NS + u64::try_from(since_unix.as_nanos() / 100).unwrap_or(u64::MAX)
}

/// A timestamp half of a record or attribute block as a comparable FILETIME.
fn to_filetime(units: &FILETIME) -> u64 {
    (u64::from(units.dwHighDateTime) << 32) | u64::from(units.dwLowDateTime)
}

/// The 64-bit length the record carries, which is what `dir /s` reports.
fn record_length(find: &WIN32_FIND_DATAW) -> u64 {
    (u64::from(find.nFileSizeHigh) << 32) | u64::from(find.nFileSizeLow)
}

/// True when a path is absent as a file, the way `File.Exists` answers: an
/// unreadable path and a directory are both absence for a file.
fn file_is_absent(path: &str) -> bool {
    let attrs = unsafe { GetFileAttributesW(as_pcwstr(&encode(path))) };
    attrs == INVALID_FILE_ATTRIBUTES || attrs & FILE_ATTRIBUTE_DIRECTORY.0 != 0
}

/// Fresh attributes and timestamp of one entry, or `None` when it cannot be read
/// any more. One call answers both halves, which is why the pre-remove guard
/// costs a single round trip instead of the two the managed pass makes.
fn fresh_state(path: &str) -> Option<(u32, u64)> {
    let mut data = WIN32_FILE_ATTRIBUTE_DATA::default();
    if unsafe {
        GetFileAttributesExW(
            as_pcwstr(&encode(path)),
            GetFileExInfoStandard,
            (&mut data as *mut WIN32_FILE_ATTRIBUTE_DATA).cast(),
        )
    }
    .is_err()
    {
        return None;
    }
    Some((data.dwFileAttributes, to_filetime(&data.ftLastWriteTime)))
}

/// Applies the managed policy to one record. A child directory comes back for the
/// caller to descend, because only the caller owns the traversal order.
fn decide(
    sweep: &mut Sweep,
    dir: &str,
    cutoff: u64,
    delete: bool,
    find: &WIN32_FIND_DATAW,
) -> Option<String> {
    let flags = find.dwFileAttributes;
    if flags & REPARSE_OR_SYSTEM != 0 {
        sweep.skipped += 1;
        return None;
    }
    if flags & FILE_ATTRIBUTE_DIRECTORY.0 != 0 {
        // The table compares the name, not the padded find buffer: `GPUCache`
        // must not be matched against two hundred and sixty units of NUL.
        if cache_directory_is_protected(entry_units(&find.cFileName)) == Some(true) {
            sweep.skipped += 1;
            return None;
        }
        return Some(join(dir, &entry_name(&find.cFileName)));
    }
    if flags & FILE_ATTRIBUTE_READONLY.0 != 0 || to_filetime(&find.ftLastWriteTime) > cutoff {
        sweep.skipped += 1;
        return None;
    }
    sweep.eligible += 1;
    sweep.eligible_bytes = sweep.eligible_bytes.saturating_add(record_length(find));
    if !delete {
        return None;
    }
    let path = join(dir, &entry_name(&find.cFileName));
    let still_removal_worthy = fresh_state(&path).is_some_and(|(now, written)| {
        now & (REPARSE_OR_SYSTEM | FILE_ATTRIBUTE_READONLY.0) == 0 && written <= cutoff
    });
    if !still_removal_worthy {
        sweep.skipped += 1;
    } else if unsafe { DeleteFileW(as_pcwstr(&encode(&path))) }.is_ok() && file_is_absent(&path) {
        sweep.removed += 1;
        sweep.removed_bytes = sweep.removed_bytes.saturating_add(record_length(find));
    } else {
        // Either the remove was refused or the path is still there, which is the
        // same conservative answer the managed pass reports as a failure.
        sweep.failed += 1;
    }
    None
}

/// Sweeps every entry below `root`, leaving `root` itself alone the way the
/// managed traversal only descends into it. `delete` removes what the policy
/// accepts; without it the pass is the preview, which counts and never opens.
///
/// `min_age_ticks` is the cutoff width in units of 100 ns, `max_visited` and
/// `max_dirs` are the caps that keep a sweep from walking an unbounded tree, and
/// `cancel` is polled once per directory. `None` is no verdict: an uninspectable
/// or linked root, a cancelled pass, or a tree deeper than the walk may descend,
/// each of which the caller answers with its own traversal.
pub fn sweep(
    root: &str,
    delete: bool,
    min_age_ticks: i64,
    max_visited: i64,
    max_dirs: i64,
    cancel: *const i32,
) -> Option<String> {
    let attrs = unsafe { GetFileAttributesW(as_pcwstr(&encode(root))) };
    if attrs == INVALID_FILE_ATTRIBUTES || attrs & REPARSE_OR_SYSTEM != 0 {
        return None;
    }
    let cutoff = now_filetime().saturating_sub(u64::try_from(min_age_ticks).unwrap_or(0));
    let mut sweep = Sweep::default();
    let mut find = WIN32_FIND_DATAW::default();
    let mut stack: Vec<(String, usize)> = vec![(root.to_owned(), 0)];
    let mut directories = 0u64;
    while let Some((dir, depth)) = stack.pop() {
        if !cancel.is_null() && unsafe { std::ptr::read_volatile(cancel) } != 0 {
            return None;
        }
        directories += 1;
        if over(directories, max_dirs) {
            sweep.truncated = true;
            break;
        }
        if depth >= MAX_DEPTH {
            return None;
        }
        let pattern = encode(&pattern_for(&dir));
        let Ok(handle) = (unsafe {
            FindFirstFileExW(
                as_pcwstr(&pattern),
                FindExInfoBasic,
                (&mut find as *mut WIN32_FIND_DATAW).cast(),
                FindExSearchNameMatch,
                None,
                FIND_FIRST_EX_LARGE_FETCH,
            )
        }) else {
            // This directory's own record was counted by its parent, so an
            // unreadable one is a failure the managed pass counts too.
            sweep.failed += 1;
            continue;
        };
        loop {
            if !is_dot_entry(&find.cFileName) {
                sweep.visited += 1;
                if over(sweep.visited, max_visited) {
                    sweep.truncated = true;
                    break;
                }
                if let Some(child) = decide(&mut sweep, &dir, cutoff, delete, &find) {
                    stack.push((child, depth + 1));
                }
            }
            if unsafe { FindNextFileW(handle, &mut find) }.is_err() {
                break;
            }
        }
        let _ = unsafe { FindClose(handle) };
        if sweep.truncated {
            break;
        }
    }
    Some(sweep.report())
}

/// Cap test that keeps the entry tripping the cap inside the reported count, the
/// way the managed increment-before-test does.
fn over(count: u64, limit: i64) -> bool {
    i64::try_from(count).unwrap_or(i64::MAX) > limit
}
