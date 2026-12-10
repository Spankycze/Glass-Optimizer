use super::*;
use super::part1::*;

/// The key's default value; a key without one still names the handler.
pub(super) fn default_or_label(handler: &Key, label: &str, scratch: &mut Vec<u8>) -> Option<String> {
    match read_default_text(handler, scratch) {
        Ok(Some(value)) => Some(value),
        Ok(None) => Some(label.to_owned()),
        Err(()) => None,
    }
}

/// Only a braced text is a CLSID entry; any other name is not a handler, which
/// is how the caller tells "skip this key" from "refuse the run".
pub(super) fn normalized_clsid(text: &str) -> Option<String> {
    accepts_clsid(unpadded_handler_text(text))
}

/// The padding the shell sometimes leaves around a handler name.
pub(super) fn unpadded_handler_text(text: &str) -> &str {
    text.trim()
}

/// The acceptance rule itself, so the caller can ask it without the trim and the
/// rule stays one question instead of a chain of conditions.
pub(super) fn accepts_clsid(clsid: &str) -> Option<String> {
    let braced = clsid.starts_with(CLSID_PREFIX);
    braced.then(|| clsid.to_owned())
}

/// A handler is enabled unless the Blocked list answers for it.
pub(super) fn handler_enabled(blocked: Option<&Key>, clsid: &str, scratch: &mut Vec<u8>) -> Option<bool> {
    let Some(key) = blocked else {
        return Some(true);
    };
    blocked_value_exists(key, clsid, scratch)
        .ok()
        .map(|listed| !listed)
}

/// The Blocked list the shell keeps. The outer `Option` is the run's answer:
/// `None` means the list could not be read at all.
pub(super) fn blocked_list() -> Option<Option<Key>> {
    let wide = wide(BLOCKED_PATH);
    match open_key(HKEY_CURRENT_USER, PCWSTR(wide.as_ptr())) {
        Ok(key) => Some(Some(key)),
        Err(code) if missing_key(code) => Some(None),
        Err(_) => None,
    }
}

pub fn read_rows() -> Option<String> {
    let mut names = vec![0u16; INITIAL_NAME_UNITS];
    let mut scratch = Vec::new();
    let mut output = String::with_capacity(4 * 1024);
    let mut handlers = 0usize;
    for root in ROOTS {
        collect_handler_root(root, &mut names, &mut scratch, &mut output, &mut handlers)?;
    }
    Some(output)
}

/// One root's handlers as `CLSID\tSERVER_PATH` rows.
pub(super) fn collect_handler_root(
    root: &str,
    names: &mut Vec<u16>,
    scratch: &mut Vec<u8>,
    output: &mut String,
    handlers: &mut usize,
) -> Option<()> {
    let wide = wide(root);
    let key = match open_key(HKEY_CLASSES_ROOT, PCWSTR(wide.as_ptr())) {
        Ok(key) => key,
        // A root this Windows does not carry is not a refusal.
        Err(code) if missing_key(code) => return Some(()),
        Err(_) => return None,
    };
    walk_subkeys(&key, names, |name| {
        let Some(handler) = open_listed_key(&key, name)? else {
            return Some(());
        };
        let Some(raw) = read_default_text(&handler, scratch).ok()? else {
            return Some(());
        };
        let clsid = raw.trim();
        if clsid.is_empty() {
            return Some(());
        }
        let path = server_path(clsid, scratch).ok()?;
        let _ = writeln!(output, "{}\t{}", cell(Some(clsid.to_owned())), cell(path));
        account_handler(output, handlers)
    })
}

/// Opens a key the enumeration just listed; `Some(None)` is a key that vanished
/// in between, which the caller skips.
pub(super) fn open_listed_key(parent: &Key, name: &[u16]) -> Option<Option<Key>> {
    match open_key(parent.0, PCWSTR(name.as_ptr())) {
        Ok(key) => Some(Some(key)),
        Err(code) if missing_key(code) => Some(None),
        Err(_) => None,
    }
}

/// Enumerates the subkeys of `key` and hands each name to `visit`, keeping the
/// name buffer sized to the longest name Windows reports. The walk ends at the
/// end of the list; `None` is the refusal the callers pass on.
pub(super) fn walk_subkeys(
    key: &Key,
    names: &mut Vec<u16>,
    mut visit: impl FnMut(&[u16]) -> Option<()>,
) -> Option<()> {
    let mut index = 0u32;
    let mut keys = 0usize;
    loop {
        let mut units = names.len() as u32;
        // SAFETY: `key` is live and `names` has `units` writable units.
        let status = unsafe {
            RegEnumKeyExW(
                key.0,
                index,
                Some(PWSTR(names.as_mut_ptr())),
                &mut units,
                None,
                None,
                None,
                None,
            )
        };
        match status {
            ERROR_NO_MORE_ITEMS => return Some(()),
            ERROR_MORE_DATA => {
                grow_names(names, units)?;
                continue;
            }
            ERROR_SUCCESS => {}
            _ => return None,
        }
        let written = checked_name_length(names, units)?;
        keys += 1;
        if keys > MAX_KEYS_PER_ROOT {
            return None;
        }
        visit(&names[..written])?;
        index += 1;
    }
}

/// Grows the name buffer to the length the enumeration asked for; a request
/// that would not grow it, or one past the bound, refuses the walk.
pub(super) fn grow_names(names: &mut Vec<u16>, units: u32) -> Option<()> {
    let needed = units as usize + 1;
    if needed <= names.len() || needed > MAX_NAME_UNITS {
        return None;
    }
    names.resize(needed, 0);
    Some(())
}

/// The length of the name Windows just wrote, which has to leave room for the
/// terminator and carry it.
pub(super) fn checked_name_length(names: &[u16], units: u32) -> Option<usize> {
    let written = units as usize;
    if written == 0 || written >= names.len() || names[written] != 0 {
        return None;
    }
    Some(written)
}

/// Counts one written row and refuses the snapshot once it leaves its bounds.
pub(super) fn account_handler(output: &str, handlers: &mut usize) -> Option<()> {
    if output.len() > MAX_OUTPUT_BYTES {
        return None;
    }
    *handlers += 1;
    if *handlers > MAX_HANDLERS {
        return None;
    }
    Some(())
}

/// A key path as NUL-terminated UTF-16 units.
pub(super) fn wide(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

/// A key that is simply not there, as opposed to one that cannot be read.
pub(super) fn missing_key(code: u32) -> bool {
    code == ERROR_FILE_NOT_FOUND.0 || code == ERROR_PATH_NOT_FOUND.0
}
