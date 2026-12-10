use super::*;
use super::part2::*;

impl Drop for Key {
    fn drop(&mut self) {
        // SAFETY: `Key` owns a successful RegOpenKeyExW handle.
        unsafe {
            let _ = RegCloseKey(self.0);
        }
    }
}

pub(super) fn open_key(parent: HKEY, path: PCWSTR) -> Result<Key, u32> {
    let mut handle = HKEY::default();
    // SAFETY: `path` is NUL-terminated and `handle` receives the opened key.
    let status = unsafe { RegOpenKeyExW(parent, path, Some(0), KEY_READ, &mut handle) };
    if status == ERROR_SUCCESS {
        Ok(Key(handle))
    } else {
        Err(status.0)
    }
}

pub(super) fn read_default_text(key: &Key, scratch: &mut Vec<u8>) -> Result<Option<String>, ()> {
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

pub(super) fn expand_text(source: String) -> Result<String, ()> {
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

pub(super) fn server_path(clsid: &str, scratch: &mut Vec<u8>) -> Result<Option<String>, ()> {
    let path = format!(r"CLSID\{clsid}\InprocServer32");
    let wide: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();
    match open_key(HKEY_CLASSES_ROOT, PCWSTR(wide.as_ptr())) {
        Ok(key) => read_default_text(&key, scratch),
        Err(code) if code == ERROR_FILE_NOT_FOUND.0 || code == ERROR_PATH_NOT_FOUND.0 => Ok(None),
        Err(_) => Err(()),
    }
}

pub(super) fn blocked_value_exists(key: &Key, name: &str, scratch: &mut Vec<u8>) -> Result<bool, ()> {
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
pub(super) fn collect_context_root(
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
pub(super) fn handler_clsid(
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
pub(super) fn handler_clsid_text(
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
