//! One read-only pass over the shared context-menu handler roots.

use std::fmt::Write as _;

use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Foundation::{
    ERROR_FILE_NOT_FOUND, ERROR_MORE_DATA, ERROR_NO_MORE_ITEMS, ERROR_PATH_NOT_FOUND, ERROR_SUCCESS,
};
use windows::Win32::System::Environment::ExpandEnvironmentStringsW;
use windows::Win32::System::Registry::{
    RegCloseKey, RegEnumKeyExW, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_CLASSES_ROOT,
    HKEY_CURRENT_USER, KEY_READ, REG_EXPAND_SZ, REG_SZ, REG_VALUE_TYPE,
};

use crate::reg_values::cell;

const ROOTS: [&str; 4] = [
    r"*\shellex\ContextMenuHandlers",
    r"Directory\shellex\ContextMenuHandlers",
    r"Directory\Background\shellex\ContextMenuHandlers",
    r"Folder\shellex\ContextMenuHandlers",
];
const CONTEXT_ROOTS: [&str; 3] = [
    r"*\shellex\ContextMenuHandlers",
    r"Directory\shellex\ContextMenuHandlers",
    r"Directory\Background\shellex\ContextMenuHandlers",
];
const BLOCKED_PATH: &str = r"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked";
const INITIAL_NAME_UNITS: usize = 256;
const MAX_NAME_UNITS: usize = 16_384;
const INITIAL_VALUE_BYTES: usize = 1_024;
const MAX_VALUE_BYTES: usize = 1_048_576;
const MAX_EXPANDED_UNITS: usize = 32_767;
const MAX_KEYS_PER_ROOT: usize = 4_096;
const MAX_HANDLERS: usize = 4_096;
const MAX_OUTPUT_BYTES: usize = 2 * 1024 * 1024;

struct Key(HKEY);

impl Drop for Key {
    fn drop(&mut self) {
        // SAFETY: `Key` owns a successful RegOpenKeyExW handle.
        unsafe {
            let _ = RegCloseKey(self.0);
        }
    }
}

fn open_key(parent: HKEY, path: PCWSTR) -> Result<Key, u32> {
    let mut handle = HKEY::default();
    // SAFETY: `path` is NUL-terminated and `handle` receives the opened key.
    let status = unsafe { RegOpenKeyExW(parent, path, Some(0), KEY_READ, &mut handle) };
    if status == ERROR_SUCCESS {
        Ok(Key(handle))
    } else {
        Err(status.0)
    }
}

fn read_default_text(key: &Key, scratch: &mut Vec<u8>) -> Result<Option<String>, ()> {
    if scratch.is_empty() {
        scratch.resize(INITIAL_VALUE_BYTES, 0);
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes: u32;
    let mut status;
    // SAFETY: `scratch` stays alive and writable across every retry.
    loop {
        bytes = scratch.len() as u32;
        status = unsafe {
            RegQueryValueExW(
                key.0,
                None,
                None,
                Some(&mut kind),
                Some(scratch.as_mut_ptr()),
                Some(&mut bytes),
            )
        };
        if status != ERROR_MORE_DATA {
            break;
        }
        let needed = bytes as usize;
        if needed <= scratch.len() || needed > MAX_VALUE_BYTES {
            return Err(());
        }
        scratch.resize(needed, 0);
    }
    match status {
        ERROR_FILE_NOT_FOUND => return Ok(None),
        ERROR_SUCCESS => {}
        _ => return Err(()),
    }
    if kind.0 != REG_SZ.0 && kind.0 != REG_EXPAND_SZ.0 {
        return Err(());
    }
    let taken = bytes as usize;
    if taken > scratch.len() || !taken.is_multiple_of(2) {
        return Err(());
    }
    let mut units: Vec<u16> = scratch[..taken]
        .as_chunks::<2>()
        .0
        .iter()
        .map(|pair| u16::from_le_bytes(*pair))
        .collect();
    if units.last() == Some(&0) {
        units.pop();
    }
    if units.contains(&0) {
        return Err(());
    }
    let text = String::from_utf16(&units).map_err(|_| ())?;
    if kind.0 == REG_EXPAND_SZ.0 && text.contains('%') {
        expand_text(text).map(Some)
    } else {
        Ok(Some(text))
    }
}

fn expand_text(source: String) -> Result<String, ()> {
    if source.is_empty() {
        return Ok(source);
    }
    let wide: Vec<u16> = source.encode_utf16().chain(std::iter::once(0)).collect();
    let mut capacity = INITIAL_VALUE_BYTES;
    loop {
        if capacity > MAX_EXPANDED_UNITS {
            return Err(());
        }
        let mut buffer = vec![0u16; capacity];
        // SAFETY: both UTF-16 strings are terminated and the output has `capacity` units.
        let reported =
            unsafe { ExpandEnvironmentStringsW(PCWSTR(wide.as_ptr()), Some(&mut buffer)) } as usize;
        if reported > capacity {
            capacity = reported;
            continue;
        }
        if reported == 0 {
            return Err(());
        }
        let expanded = &buffer[..reported - 1];
        if expanded.contains(&0) {
            return Err(());
        }
        return String::from_utf16(expanded).map_err(|_| ());
    }
}

fn server_path(clsid: &str, scratch: &mut Vec<u8>) -> Result<Option<String>, ()> {
    let path = format!(r"CLSID\{clsid}\InprocServer32");
    let wide: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();
    match open_key(HKEY_CLASSES_ROOT, PCWSTR(wide.as_ptr())) {
        Ok(key) => read_default_text(&key, scratch),
        Err(code) if code == ERROR_FILE_NOT_FOUND.0 || code == ERROR_PATH_NOT_FOUND.0 => Ok(None),
        Err(_) => Err(()),
    }
}

fn blocked_value_exists(key: &Key, name: &str, scratch: &mut Vec<u8>) -> Result<bool, ()> {
    if scratch.is_empty() {
        scratch.resize(INITIAL_VALUE_BYTES, 0);
    }
    let wide: Vec<u16> = name.encode_utf16().chain(std::iter::once(0)).collect();
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = scratch.len() as u32;
    // SAFETY: název je ukončený nulou a scratch zůstává zapisovatelná po celé dotazu.
    let status = unsafe {
        RegQueryValueExW(
            key.0,
            PCWSTR(wide.as_ptr()),
            None,
            Some(&mut kind),
            Some(scratch.as_mut_ptr()),
            Some(&mut bytes),
        )
    };
    match status {
        ERROR_FILE_NOT_FOUND => Ok(false),
        ERROR_SUCCESS | ERROR_MORE_DATA => {
            // RegistryKey.GetValue vrací null pro REG_NONE a REG_LINK.
            Ok(kind.0 != 0 && kind.0 != 6)
        }
        _ => Err(()),
    }
}

/// The rows of every context-menu handler the shell lists, one per handler key:
/// `NAME\tCLSID\tROOT_INDEX\tBLOCKED\n`. `None` refuses the snapshot when a key
/// that should be readable is not, or when the walk leaves its bounds.
pub(crate) fn read_context_menu_rows() -> Option<String> {
    let blocked = blocked_list()?;
    let mut names = vec![0u16; INITIAL_NAME_UNITS];
    let mut scratch = Vec::new();
    let mut output = String::with_capacity(4 * 1024);
    let mut handlers = 0usize;
    for (root_code, root) in CONTEXT_ROOTS.iter().enumerate() {
        collect_context_root(
            root,
            root_code,
            blocked.as_ref(),
            &mut names,
            &mut scratch,
            &mut output,
            &mut handlers,
        )?;
    }
    Some(output)
}

/// One root's handlers, appended in the order the shell enumerates them.
fn collect_context_root(
    root: &str,
    root_code: usize,
    blocked: Option<&Key>,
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
        let label = String::from_utf16(name).ok()?;
        let Some(clsid) = handler_clsid(&key, name, &label, scratch)? else {
            return Some(());
        };
        let enabled = handler_enabled(blocked, &clsid, scratch)?;
        let _ = writeln!(
            output,
            "{}\t{}\t{}\t{}",
            cell(Some(label)),
            cell(Some(clsid)),
            root_code,
            u8::from(!enabled)
        );
        account_handler(output, handlers)
    })
}

/// The CLSID one handler key points at, falling back to the key's own name when
/// it carries no default value. `Some(None)` skips a key that is not a CLSID
/// entry; the outer `Option` is the run's own answer, and a key that cannot be
/// read refuses it.
fn handler_clsid(
    parent: &Key,
    name: &[u16],
    label: &str,
    scratch: &mut Vec<u8>,
) -> Option<Option<String>> {
    let text = handler_clsid_text(parent, name, label, scratch)?;
    Some(normalized_clsid(&text))
}

/// The text the handler key carries, or the key's own name when it carries no
/// default value. The outer `Option` refuses the snapshot for a key that cannot
/// be read at all.
fn handler_clsid_text(
    parent: &Key,
    name: &[u16],
    label: &str,
    scratch: &mut Vec<u8>,
) -> Option<String> {
    match open_key(parent.0, PCWSTR(name.as_ptr())) {
        Ok(handler) => default_or_label(&handler, label, scratch),
        // The key went away between the listing and the open: the name stands in.
        Err(code) if code == ERROR_FILE_NOT_FOUND.0 => Some(label.to_owned()),
        Err(_) => None,
    }
}

/// The key's default value; a key without one still names the handler.
fn default_or_label(handler: &Key, label: &str, scratch: &mut Vec<u8>) -> Option<String> {
    match read_default_text(handler, scratch) {
        Ok(Some(value)) => Some(value),
        Ok(None) => Some(label.to_owned()),
        Err(()) => None,
    }
}

/// The one character a CLSID entry starts with; the shell writes nothing else
/// that names a handler here.
const CLSID_PREFIX: char = '{';

/// Only a braced text is a CLSID entry; any other name is not a handler, which
/// is how the caller tells "skip this key" from "refuse the run".
fn normalized_clsid(text: &str) -> Option<String> {
    accepts_clsid(unpadded_handler_text(text))
}

/// The padding the shell sometimes leaves around a handler name.
fn unpadded_handler_text(text: &str) -> &str {
    text.trim()
}

/// The acceptance rule itself, so the caller can ask it without the trim and the
/// rule stays one question instead of a chain of conditions.
fn accepts_clsid(clsid: &str) -> Option<String> {
    let braced = clsid.starts_with(CLSID_PREFIX);
    braced.then(|| clsid.to_owned())
}

/// A handler is enabled unless the Blocked list answers for it.
fn handler_enabled(blocked: Option<&Key>, clsid: &str, scratch: &mut Vec<u8>) -> Option<bool> {
    let Some(key) = blocked else {
        return Some(true);
    };
    blocked_value_exists(key, clsid, scratch)
        .ok()
        .map(|listed| !listed)
}

/// The Blocked list the shell keeps. The outer `Option` is the run's answer:
/// `None` means the list could not be read at all.
fn blocked_list() -> Option<Option<Key>> {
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
fn collect_handler_root(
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
fn open_listed_key(parent: &Key, name: &[u16]) -> Option<Option<Key>> {
    match open_key(parent.0, PCWSTR(name.as_ptr())) {
        Ok(key) => Some(Some(key)),
        Err(code) if missing_key(code) => Some(None),
        Err(_) => None,
    }
}

/// Enumerates the subkeys of `key` and hands each name to `visit`, keeping the
/// name buffer sized to the longest name Windows reports. The walk ends at the
/// end of the list; `None` is the refusal the callers pass on.
fn walk_subkeys(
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
fn grow_names(names: &mut Vec<u16>, units: u32) -> Option<()> {
    let needed = units as usize + 1;
    if needed <= names.len() || needed > MAX_NAME_UNITS {
        return None;
    }
    names.resize(needed, 0);
    Some(())
}

/// The length of the name Windows just wrote, which has to leave room for the
/// terminator and carry it.
fn checked_name_length(names: &[u16], units: u32) -> Option<usize> {
    let written = units as usize;
    if written == 0 || written >= names.len() || names[written] != 0 {
        return None;
    }
    Some(written)
}

/// Counts one written row and refuses the snapshot once it leaves its bounds.
fn account_handler(output: &str, handlers: &mut usize) -> Option<()> {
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
fn wide(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

/// A key that is simply not there, as opposed to one that cannot be read.
fn missing_key(code: u32) -> bool {
    code == ERROR_FILE_NOT_FOUND.0 || code == ERROR_PATH_NOT_FOUND.0
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_widened_buffer_only_grows_and_only_inside_its_bound() {
        let mut names = vec![0u16; 4];
        assert_eq!(grow_names(&mut names, 9), Some(()));
        assert_eq!(names.len(), 10);
        // A request the buffer already covers is not an answer to grow it.
        assert_eq!(grow_names(&mut names, 2), None);
        assert_eq!(
            grow_names(&mut names, MAX_NAME_UNITS as u32 + 1),
            None,
            "past the bound"
        );
    }

    #[test]
    fn a_reported_name_needs_its_terminator_inside_the_buffer() {
        let mut names = vec![0u16; 8];
        names[..3].copy_from_slice(&[0x41, 0x42, 0x43]);
        assert_eq!(checked_name_length(&names, 3), Some(3));
        // No units, no room for the terminator, or a name that runs on.
        assert_eq!(checked_name_length(&names, 0), None);
        assert_eq!(checked_name_length(&names, 8), None);
        names[3] = 0x44;
        assert_eq!(checked_name_length(&names, 3), None);
    }

    #[test]
    fn a_key_that_is_missing_is_not_a_key_that_fails() {
        assert!(missing_key(ERROR_FILE_NOT_FOUND.0));
        assert!(missing_key(ERROR_PATH_NOT_FOUND.0));
        assert!(!missing_key(ERROR_SUCCESS.0));
        assert!(!missing_key(5));
    }

    #[test]
    fn a_shell_path_becomes_terminated_utf16() {
        assert_eq!(wide(""), vec![0]);
        let path = wide(r"*\shellex");
        assert_eq!(path.last(), Some(&0));
        assert_eq!(
            String::from_utf16(&path[..path.len() - 1]).unwrap(),
            r"*\shellex"
        );
    }

    #[test]
    fn the_acceptance_rule_is_the_prefix_and_nothing_else() {
        assert_eq!(accepts_clsid("{A}"), Some("{A}".to_owned()));
        assert_eq!(accepts_clsid("{"), Some("{".to_owned()));
        assert_eq!(accepts_clsid("A}"), None);
        assert_eq!(accepts_clsid(""), None);
        // The padding is the caller's step, not the rule's.
        assert_eq!(unpadded_handler_text("  {A}  "), "{A}");
        assert_eq!(unpadded_handler_text(""), "");
    }

    #[test]
    fn only_a_braced_text_is_a_clsid_entry() {
        let clsid = "{645FF040-5081-101B-9F08-00AA002F954E}";
        assert_eq!(
            normalized_clsid(&format!("  {clsid} ")),
            Some(clsid.to_owned())
        );
        // A bare name is not a handler; the caller skips it rather than refusing.
        assert_eq!(normalized_clsid("Some.Name"), None);
        assert_eq!(normalized_clsid("   "), None);
        // The check is on the first trimmed character only, as the shell means it.
        assert_eq!(normalized_clsid("{half"), Some("{half".to_owned()));
    }

    #[test]
    fn a_handler_without_a_blocked_list_is_enabled() {
        let mut scratch = Vec::new();
        assert_eq!(
            handler_enabled(None, "{645FF040-5081-101B-9F08-00AA002F954E}", &mut scratch),
            Some(true)
        );
    }
}
