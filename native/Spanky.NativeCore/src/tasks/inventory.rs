use super::*;

/// `TASK_HIDDEN`, matching the flag the managed walk passed to `GetTasks`.
const TASK_HIDDEN: i32 = 1;

/// Largest number of encoded rows. A key that cannot finish must not return a
/// truncated inventory, because a partial task list would look complete.
const MAX_TASKS: usize = 8192;

/// Folder nesting the stack walk tolerates before it refuses a verdict.
const MAX_DEPTH: usize = 64;

/// Byte ceiling for the encoded rows.
const MAX_OUTPUT_BYTES: usize = 2 * 1024 * 1024;

/// Entries taken per `IEnumVARIANT::Next` call. Measured over 188 tasks: 64 is
/// as fast as a batch covering the whole tree and faster than 16.
pub(crate) const ENUM_CHUNK: usize = 64;

pub(crate) const OPEN_COMMAND: [u16; 9] = [
    b'<' as u16,
    b'C' as u16,
    b'o' as u16,
    b'm' as u16,
    b'm' as u16,
    b'a' as u16,
    b'n' as u16,
    b'd' as u16,
    b'>' as u16,
];

pub(crate) const CLOSE_COMMAND: [u16; 10] = [
    b'<' as u16,
    b'/' as u16,
    b'C' as u16,
    b'o' as u16,
    b'm' as u16,
    b'm' as u16,
    b'a' as u16,
    b'n' as u16,
    b'd' as u16,
    b'>' as u16,
];

pub(crate) const BOOT_TRIGGER: [u16; 12] = [
    b'<' as u16,
    b'B' as u16,
    b'o' as u16,
    b'o' as u16,
    b't' as u16,
    b'T' as u16,
    b'r' as u16,
    b'i' as u16,
    b'g' as u16,
    b'g' as u16,
    b'e' as u16,
    b'r' as u16,
];

pub(crate) const LOGON_TRIGGER: [u16; 13] = [
    b'<' as u16,
    b'L' as u16,
    b'o' as u16,
    b'g' as u16,
    b'o' as u16,
    b'n' as u16,
    b'T' as u16,
    b'r' as u16,
    b'i' as u16,
    b'g' as u16,
    b'g' as u16,
    b'e' as u16,
    b'r' as u16,
];

/// ASCII case folding over a UTF-16 unit, matching `OrdinalIgnoreCase`: only
/// A-Z folds, so characters such as `@` and `` ` `` stay distinct.
pub(crate) fn fold(unit: u16) -> u16 {
    if (0x41..=0x5A).contains(&unit) {
        unit + 0x20
    } else {
        unit
    }
}

/// Index of the first `marker` at or after `from`, mirroring `IndexOf` with
/// `OrdinalIgnoreCase`.
pub(crate) fn find_marker(text: &[u16], marker: &[u16], from: usize) -> Option<usize> {
    if marker.is_empty() || text.len() < marker.len() {
        return None;
    }
    let last = text.len() - marker.len();
    (from.min(last)..=last).find(|&start| {
        text[start..start + marker.len()]
            .iter()
            .zip(marker)
            .all(|(unit, byte)| fold(*unit) == fold(*byte))
    })
}

/// Case-insensitive `Contains` for an ASCII marker.
pub(crate) fn contains_marker(text: &[u16], marker: &[u16]) -> bool {
    find_marker(text, marker, 0).is_some()
}

/// Returns `true` when the definition declares a boot or logon trigger and the
/// raw (still HTML-encoded) `<Command>` body. The caller decodes and expands it
/// so the entity handling stays the single managed implementation.
pub(crate) fn startup_command(xml: &[u16]) -> (bool, Option<String>) {
    let startup = contains_marker(xml, &BOOT_TRIGGER) || contains_marker(xml, &LOGON_TRIGGER);
    if !startup {
        return (false, None);
    }
    let Some(open) = find_marker(xml, &OPEN_COMMAND, 0) else {
        return (true, None);
    };
    let start = open + OPEN_COMMAND.len();
    let Some(end) = find_marker(xml, &CLOSE_COMMAND, start) else {
        return (true, None);
    };
    // An empty or inverted body yields no executable, exactly as the managed
    // reader reported `null` for it.
    if end <= start {
        return (true, None);
    }
    (true, Some(String::from_utf16_lossy(&xml[start..end])))
}

/// Emits one task row. `None` means no verdict rather than a skipped task; only
/// an empty path yields no row and still counts as read.
fn emit_task(
    task: &IRegisteredTask,
    enrich: bool,
    rows: &mut String,
    encoded: &mut usize,
) -> Option<()> {
    // The path is what the caller keys on, so an unreadable one is not a
    // skipped row but a missing verdict.
    let path = unsafe { task.Path() }.ok()?;
    let enabled = unsafe { task.Enabled() }.ok()?;
    let text: &[u16] = &path;
    if text.is_empty() {
        // The managed reader skipped such entries rather than inventing a
        // path for them, so an empty path carries no row.
        return Some(());
    }
    let (startup, command) = if enrich {
        match unsafe { task.Xml() } {
            Ok(xml) => startup_command(&xml),
            Err(_) => return None,
        }
    } else {
        (false, None)
    };
    let _ = writeln!(
        rows,
        "{}\t{}\t{}\t{}",
        cell(Some(String::from_utf16_lossy(text))),
        i32::from(enabled.0 != 0),
        i32::from(startup),
        cell(command),
    );
    *encoded += 1;
    if *encoded > MAX_TASKS || rows.len() > MAX_OUTPUT_BYTES {
        return None;
    }
    Some(())
}

/// Encodes every task in one folder as `path\tenabled\tstartup\tcommand` rows
/// and recurses into its subfolders.
///
/// A task that cannot be read or an exhausted limit aborts the whole inventory
/// rather than publishing a shorter list, because the caller treats the list as
/// the complete set of scheduled tasks.
fn walk_folder(
    folder: &ITaskFolder,
    enrich: bool,
    depth: usize,
    rows: &mut String,
    encoded: &mut usize,
    cancel: *const i32,
) -> Option<()> {
    if depth > MAX_DEPTH {
        return None;
    }
    let tasks = unsafe { folder.GetTasks(TASK_HIDDEN) }.ok()?;
    let enumerator: IEnumVARIANT = unsafe { tasks._NewEnum() }.ok()?.cast().ok()?;
    enumerate(enumerator, cancel, |slot| {
        let task = cast_slot::<IRegisteredTask>(slot)?;
        emit_task(&task, enrich, rows, encoded)
    })?;

    let children = unsafe { folder.GetFolders(0) }.ok()?;
    let child_enumerator: IEnumVARIANT = unsafe { children._NewEnum() }.ok()?.cast().ok()?;
    enumerate(child_enumerator, cancel, |slot| {
        let child = cast_slot::<ITaskFolder>(slot)?;
        walk_folder(&child, enrich, depth + 1, rows, encoded, cancel)
    })
}

/// Reads the whole task tree of the local machine as tab-separated rows.
///
/// `None` means no verdict: COM could not be initialized, the scheduler could
/// not be reached, a task or folder could not be read, cancellation was
/// requested, or a bound was exceeded. `cancel` is an optional pointer to an
/// `i32` flag polled per entry and per batch.
pub fn read_inventory(enrich: bool, cancel: *const i32) -> Option<String> {
    let (_apartment, service) = connect()?;
    let root = unsafe { service.GetFolder(&BSTR::from("\\")) }.ok()?;

    let mut rows = String::new();
    let mut encoded = 0usize;
    walk_folder(&root, enrich, 1, &mut rows, &mut encoded, cancel)?;
    Some(rows)
}
