//! Task-name splitting: the trimmed `/TN` form the single-name entry points
//! take, the exact-length batch split the batched rows take, and the untrimmed
//! split the managed enable batch takes.

/// Splits a `schtasks /TN` name into the folder to open and the leaf to act on.
/// `Task` and `\Task` both address the root folder, `\ASUS\Agent` addresses the
/// leaf `Agent` inside `\ASUS`.
pub(super) fn split_name(name: &str) -> Option<(&str, &str)> {
    let trimmed = name.trim();
    if trimmed.is_empty() {
        return None;
    }
    match trimmed.rfind('\\') {
        Some(position) if position + 1 < trimmed.len() => {
            let folder = &trimmed[..position];
            Some((
                if folder.is_empty() { "\\" } else { folder },
                &trimmed[position + 1..],
            ))
        }
        _ => Some(("\\", trimmed.trim_start_matches('\\'))),
    }
}

/// The longest task path a caller may address, matching the bound every other
/// entry point in this module uses for a `/TN` name.
pub(super) const RUNTIME_MAX_NAME_UNITS: usize = 260;
/// A batch bigger than this is an argument error rather than a slow read: the
/// consumers pass one page of candidates, not the whole store.
pub(super) const RUNTIME_MAX_NAMES: i32 = 4096;

/// Splits the concatenated UTF-16 name buffer into exactly `count` names. A
/// buffer that runs out, carries an empty or oversized name, or holds more names
/// than announced yields `None`: a truncated batch must never be answered with
/// rows that look like verdicts.
pub(super) fn split_names(units: &[u16], count: usize) -> Option<Vec<String>> {
    let mut names = Vec::with_capacity(count);
    let mut start = 0usize;
    for (position, unit) in units.iter().enumerate() {
        if *unit != 0 {
            continue;
        }
        let piece = &units[start..position];
        if piece.is_empty() || piece.len() > RUNTIME_MAX_NAME_UNITS {
            return None;
        }
        names.push(String::from_utf16(piece).ok()?);
        start = position + 1;
        if names.len() == count {
            // Anything after the announced last name means the caller and this
            // reader disagree about the batch size.
            return if units[start..].iter().any(|unit| *unit != 0) {
                None
            } else {
                Some(names)
            };
        }
    }
    None
}

/// Splits a task path the way the managed batch does: the folder is everything
/// before the last separator, the root when that separator is absent or leading,
/// and the leaf is everything after it. Nothing is trimmed, because a name the
/// scheduler must reject should reach the scheduler rather than a cleaned-up
/// variant of it.
pub(super) fn split_managed_path(path: &str) -> (&str, &str) {
    match path.rfind('\\') {
        None => ("\\", path),
        Some(0) => ("\\", &path[1..]),
        Some(position) => (&path[..position], &path[position + 1..]),
    }
}
