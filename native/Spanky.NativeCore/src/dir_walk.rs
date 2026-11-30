//! Recursive directory usage walk through `kernel32` find APIs.
//!
//! The managed size scan enumerates a tree and then pays two more metadata
//! round trips per file — a reparse check and a length stat — even though the
//! directory record handed back by `FindNextFileW` already carries attributes
//! and the 64-bit size. This module answers the aggregate in a single
//! enumeration pass, which also avoids materialising every path in the tree.
//!
//! Only totals are reported. The callers that delete files still need the path
//! list and keep their own traversal, so this stays a read-only helper.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Condvar, Mutex};
use windows::Win32::Storage::FileSystem::{
    FindClose, FindFirstFileW, FindNextFileW, GetFileAttributesW, FILE_ATTRIBUTE_DIRECTORY,
    FILE_ATTRIBUTE_REPARSE_POINT, INVALID_FILE_ATTRIBUTES, WIN32_FIND_DATAW,
};

/// Width of `WIN32_FIND_DATAW::cFileName`.
const FIND_NAME_UNITS: usize = 260;

/// Concurrent find handles. The walk costs about one directory index read per
/// directory, so a few readers overlap that wait; more would only steal I/O
/// from the UI process that called us.
const WALK_WORKERS: usize = 4;

/// Depth at which the walk stops descending and reports itself limited, so the
/// caller can fall back instead of accepting an undercount.
pub(crate) const MAX_DEPTH: usize = 128;

/// Native path separator, spelled numerically so this file has no escaped literal.
pub const SEPARATOR: char = '\u{5c}';

/// Extended-length prefix: disables path parsing, which is what lets the walk
/// survive the deep cache trees that a `MAX_PATH` build truncates.
pub const EXTENDED_PREFIX: &str = "\\\\?\\";

/// Aggregate totals for one rooted, reparse-safe recursive walk.
#[derive(Default)]
pub struct Usage {
    pub files: u64,
    pub bytes: u64,
    pub dirs: u64,
    pub reparse: u64,
    pub errors: u64,
    pub depth_limited: u64,
}

impl Usage {
    /// Adds another reader's totals. Every field is a plain count, so the sum
    /// does not depend on the order the directories were visited in.
    fn absorb(&mut self, other: &Usage) {
        self.files += other.files;
        self.bytes += other.bytes;
        self.dirs += other.dirs;
        self.reparse += other.reparse;
        self.errors += other.errors;
        self.depth_limited += other.depth_limited;
    }
}

/// True once the caller asked the walk to stop.
fn cancelled(cancel: *const i32) -> bool {
    !cancel.is_null() && unsafe { std::ptr::read_volatile(cancel) } != 0
}

/// Directories waiting to be expanded, plus the count of readers holding one.
struct Pending {
    dirs: Vec<(String, usize)>,
    busy: usize,
}

/// Work list shared by the walk's reader threads.
struct Queue {
    state: Mutex<Pending>,
    ready: Condvar,
    aborted: AtomicBool,
    cancel: usize,
}

impl Queue {
    fn new(dirs: Vec<(String, usize)>, cancel: *const i32) -> Self {
        Self {
            state: Mutex::new(Pending { dirs, busy: 0 }),
            ready: Condvar::new(),
            aborted: AtomicBool::new(false),
            cancel: cancel as usize,
        }
    }

    /// Takes one directory to expand, waiting while other readers still have
    /// work that may reveal more directories. `None` ends this reader.
    fn take(&self) -> Option<(String, usize)> {
        let mut guard = self
            .state
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner());
        loop {
            if self.aborted.load(Ordering::Relaxed) {
                return None;
            }
            if let Some(item) = guard.dirs.pop() {
                guard.busy += 1;
                return Some(item);
            }
            if guard.busy == 0 {
                return None;
            }
            guard = self
                .ready
                .wait(guard)
                .unwrap_or_else(|poisoned| poisoned.into_inner());
        }
    }

    /// Publishes what one expansion found and releases the held directory.
    fn publish(&self, children: Vec<(String, usize)>) {
        let mut guard = self
            .state
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner());
        guard.dirs.extend(children);
        guard.busy -= 1;
        self.ready.notify_all();
    }

    fn abort(&self) {
        self.aborted.store(true, Ordering::Relaxed);
        self.ready.notify_all();
    }
}

/// Enumerates one directory into `usage` and returns its subdirectories.
///
/// The record for the directory itself was counted by its parent, so an
/// unreadable directory is one error and nothing else.
fn expand_one(dir: &str, depth: usize, usage: &mut Usage, children: &mut Vec<(String, usize)>) {
    if depth >= MAX_DEPTH {
        usage.depth_limited += 1;
        return;
    }
    let mut find = WIN32_FIND_DATAW::default();
    let pattern = encode(&pattern_for(dir));
    let Ok(handle) = (unsafe { FindFirstFileW(as_pcwstr(&pattern), &mut find) }) else {
        usage.errors += 1;
        return;
    };
    let mut first = true;
    loop {
        if first {
            first = false;
        } else if !is_dot_entry(&find.cFileName) {
            let flags = find.dwFileAttributes;
            if flags & FILE_ATTRIBUTE_REPARSE_POINT.0 != 0 {
                usage.reparse += 1;
            } else if flags & FILE_ATTRIBUTE_DIRECTORY.0 != 0 {
                usage.dirs += 1;
                children.push((join(dir, &entry_name(&find.cFileName)), depth + 1));
            } else {
                usage.files += 1;
                usage.bytes += (u64::from(find.nFileSizeHigh) << 32) | u64::from(find.nFileSizeLow);
            }
        }
        if unsafe { FindNextFileW(handle, &mut find) }.is_err() {
            break;
        }
    }
    let _ = unsafe { FindClose(handle) };
}

/// Walks `root` without following reparse points. `None` means the root itself
/// could not be inspected, the walk was cancelled, or a reader stopped before
/// reporting its totals, so the caller must keep its own answer.
///
/// `cancel` is polled once per directory; a nonzero value aborts the walk. The
/// cost of a walk is one directory index read per directory, so the frontier is
/// expanded by up to `WALK_WORKERS` readers once it is large enough to pay for
/// the threads. Every field of the answer is a count, so the row a caller sees
/// does not depend on which reader visited which directory.
pub fn walk(root: &str, cancel: *const i32) -> Option<Usage> {
    let mut usage = Usage::default();
    let attrs = unsafe { GetFileAttributesW(as_pcwstr(&encode(root))) };
    if attrs == INVALID_FILE_ATTRIBUTES {
        return None;
    }
    if attrs & FILE_ATTRIBUTE_REPARSE_POINT.0 != 0 {
        return Some(usage);
    }
    if attrs & FILE_ATTRIBUTE_DIRECTORY.0 == 0 {
        usage.files = 1;
        return Some(usage);
    }

    let mut frontier: Vec<(String, usize)> = vec![(root.to_owned(), 0)];
    // Small trees finish before a thread would start, so they never pay for one.
    while frontier.len() < WALK_WORKERS {
        let Some((dir, depth)) = frontier.pop() else {
            return Some(usage);
        };
        if cancelled(cancel) {
            return None;
        }
        expand_one(&dir, depth, &mut usage, &mut frontier);
    }

    let queue = Queue::new(frontier, cancel);
    let workers = std::thread::available_parallelism()
        .map(|value| value.get())
        .unwrap_or(1)
        .clamp(1, WALK_WORKERS);
    let parts = std::thread::scope(|scope| {
        let readers: Vec<_> = (0..workers)
            .map(|_| {
                scope.spawn(|| {
                    let mut local = Usage::default();
                    let cancel = queue.cancel as *const i32;
                    while let Some((dir, depth)) = queue.take() {
                        if cancelled(cancel) {
                            queue.abort();
                            break;
                        }
                        let mut children = Vec::new();
                        expand_one(&dir, depth, &mut local, &mut children);
                        queue.publish(children);
                    }
                    local
                })
            })
            .collect();
        let mut parts = Vec::with_capacity(readers.len());
        let mut stalled = false;
        for reader in readers {
            match reader.join() {
                Ok(local) => parts.push(local),
                // A reader that stopped cannot have counted its whole slice, and
                // an undercount reported as a total would be worse than a fallback.
                Err(_) => stalled = true,
            }
        }
        (parts, stalled)
    });
    let (parts, stalled) = parts;
    if stalled || queue.aborted.load(Ordering::Relaxed) {
        return None;
    }
    for part in &parts {
        usage.absorb(part);
    }
    Some(usage)
}

/// Builds the wildcard pattern for one directory.
pub(crate) fn pattern_for(dir: &str) -> String {
    if dir.starts_with(EXTENDED_PREFIX) {
        format!("{dir}{SEPARATOR}*")
    } else {
        format!("{EXTENDED_PREFIX}{dir}{SEPARATOR}*")
    }
}

/// Appends one entry without doubling a trailing separator.
pub(crate) fn join(dir: &str, name: &str) -> String {
    if dir.ends_with(SEPARATOR) {
        format!("{dir}{name}")
    } else {
        format!("{dir}{SEPARATOR}{name}")
    }
}

/// Borrows the entry name of a find record up to its terminating NUL, which is
/// the unit count a name comparison may see: the units behind it are padding.
pub(crate) fn entry_units(raw: &[u16; FIND_NAME_UNITS]) -> &[u16] {
    let end = raw.iter().position(|c| *c == 0).unwrap_or(raw.len());
    &raw[..end]
}

/// Reads a NUL-terminated UTF-16 entry name out of the find buffer.
pub(crate) fn entry_name(raw: &[u16; FIND_NAME_UNITS]) -> String {
    String::from_utf16_lossy(entry_units(raw))
}

/// Tells the `.` and `..` records apart without materialising their name.
///
/// Files dominate a recursive scan and their names never leave the loop, so
/// only directories are worth a `String`; the dot records are the two cases
/// where even that allocation would be wasted.
pub(crate) fn is_dot_entry(raw: &[u16; FIND_NAME_UNITS]) -> bool {
    let mut len = 0usize;
    while len < raw.len() && raw[len] != 0 {
        len += 1;
    }
    let dot = u16::from(b'.');
    (len == 1 && raw[0] == dot) || (len == 2 && raw[0] == dot && raw[1] == dot)
}

/// Borrows a NUL-terminated UTF-16 buffer as a `PCWSTR`.
pub(crate) fn as_pcwstr(units: &[u16]) -> windows::core::PCWSTR {
    windows::core::PCWSTR(units.as_ptr())
}

/// Encodes a path with its terminating NUL for a Win32 wide call.
pub(crate) fn encode(path: &str) -> Vec<u16> {
    path.encode_utf16().chain(std::iter::once(0)).collect()
}
