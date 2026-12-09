//! The task-definition scan inside the BSTR the scheduler already allocated:
//! ASCII case folding, marker search and the raw startup `<Command>` body.

const OPEN_COMMAND: [u16; 9] = [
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

const CLOSE_COMMAND: [u16; 10] = [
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

const BOOT_TRIGGER: [u16; 12] = [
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

const LOGON_TRIGGER: [u16; 13] = [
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
pub(super) fn fold(unit: u16) -> u16 {
    if (0x41..=0x5A).contains(&unit) {
        unit + 0x20
    } else {
        unit
    }
}

/// Index of the first `marker` at or after `from`, mirroring `IndexOf` with
/// `OrdinalIgnoreCase`.
pub(super) fn find_marker(text: &[u16], marker: &[u16], from: usize) -> Option<usize> {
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
pub(super) fn contains_marker(text: &[u16], marker: &[u16]) -> bool {
    find_marker(text, marker, 0).is_some()
}

/// Returns `true` when the definition declares a boot or logon trigger and the
/// raw (still HTML-encoded) `<Command>` body. The caller decodes and expands it
/// so the entity handling stays the single managed implementation.
pub(super) fn startup_command(xml: &[u16]) -> (bool, Option<String>) {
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
