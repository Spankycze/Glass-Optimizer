use super::*;
use super::part1::*;

/// One `MULTI_SZ` element, refusing the empty and the multi-valued ones because
/// the tool spells those across several lines.
pub(super) fn single_of(bytes: &[u8]) -> Option<String> {
    if !bytes.len().is_multiple_of(2) {
        return None;
    }
    let units: Vec<u16> = bytes
        .as_chunks::<2>()
        .0
        .iter()
        .map(|pair| u16::from_le_bytes([pair[0], pair[1]]))
        .collect();
    let parts: Vec<Vec<u16>> = units
        .split(|unit| *unit == 0)
        .filter(|part| !part.is_empty())
        .map(|part| part.to_vec())
        .collect();
    if parts.len() != 1 {
        return None;
    }
    Some(String::from_utf16_lossy(&parts[0]))
}

pub(super) fn number_of(bytes: &[u8]) -> Option<u64> {
    if bytes.len() != 8 {
        return None;
    }
    Some(u64::from_le_bytes(bytes.try_into().ok()?))
}

/// Renders one element the way `bcdedit` would print it, or `None` when the
/// payload does not match the shape the setting's id promises.
pub(super) fn render(setting: Setting, kind: u32, bytes: &[u8]) -> Option<String> {
    match setting.format {
        Format::Text if kind == KIND_SZ || kind == KIND_EXPAND_SZ => text_of(bytes),
        Format::Boolean if kind == KIND_BINARY => match bytes {
            [0] => Some("No".to_string()),
            [1] => Some("Yes".to_string()),
            _ => None,
        },
        Format::Hex if kind == KIND_BINARY => number_of(bytes).map(|value| format!("0x{value:X}")),
        Format::Token(table) if kind == KIND_BINARY => {
            let value = number_of(bytes)?;
            table
                .iter()
                .find(|(known, _)| *known == value)
                .map(|(_, name)| (*name).to_string())
        }
        _ => None,
    }
}

/// The object `bcdedit` means by `{current}`: the boot manager's default.
///
/// Resolved the way the firmware resolves it rather than by a constant, because
/// the GUID is per-installation and a stale guess would answer for the wrong
/// operating system. Exactly one boot manager and exactly one default element
/// are required.
pub(super) fn resolve_current(objects: HKEY) -> Option<String> {
    let names = children(objects)?;

    let mut managers: Vec<&String> = Vec::new();
    for name in &names {
        match object_type(objects, name) {
            Some(TYPE_BOOT_MANAGER) => managers.push(name),
            Some(_) => {}
            // An unreadable object could be a second boot manager; skipping it
            // would turn a partial classification into "exactly one".
            None => return None,
        }
    }
    if managers.len() != 1 {
        return None;
    }

    let elements = open_below(objects, &format!("{}\\Elements", managers[0]))?;
    let value = read_element(&elements, &format!("{ID_DEFAULT:08x}"));
    let _ = unsafe { RegCloseKey(elements) };
    let (kind, bytes) = value??;
    if kind != KIND_MULTI_SZ {
        return None;
    }
    Some(single_of(&bytes)?.to_lowercase())
}

/// The `Element` value of one element id below an `Elements` key.
pub(super) fn read_element(elements: &HKEY, id: &str) -> Option<Option<(u32, Vec<u8>)>> {
    let key = open_below(*elements, id)?;
    let value = read_value(key, "Element");
    let _ = unsafe { RegCloseKey(key) };
    value
}

/// The `{current}` settings the table covers, as `name\tvalue` rows ordered by
/// name, or `None` when no answer can be trusted.
///
/// The hive is opened once and everything below it is reached through that
/// handle, so the whole read costs a handful of opens rather than a walk from
/// the root per setting.
pub fn current_rows() -> Option<String> {
    let objects = open(OBJECTS)?;
    let rows = rows_below(objects);
    let _ = unsafe { RegCloseKey(objects) };
    rows
}

pub(super) fn rows_below(objects: HKEY) -> Option<String> {
    let object = resolve_current(objects)?;
    // The element ids below name different settings depending on the object
    // type, so a table keyed by a boot application's meaning is only valid for
    // a boot application.
    if object_type(objects, &object) != Some(TYPE_BOOT_APPLICATION) {
        return None;
    }
    let elements = open_below(objects, &format!("{object}\\Elements"))?;
    let present = children(elements);
    let present = match present {
        Some(names) => names,
        None => {
            let _ = unsafe { RegCloseKey(elements) };
            return None;
        }
    };

    let mut rows = String::new();
    let mut verdict = Some(());
    for setting in SETTINGS.iter() {
        let id = format!("{:08x}", setting.id);
        if !present.iter().any(|name| name.eq_ignore_ascii_case(&id)) {
            continue;
        }
        // An element the enumeration listed but whose value cannot be read says
        // nothing about the settings the rest of the rows would claim.
        let Some(Some((kind, bytes))) = read_element(&elements, &id) else {
            verdict = None;
            break;
        };
        let Some(rendered) = render(*setting, kind, &bytes) else {
            verdict = None;
            break;
        };
        let _ = std::fmt::write(&mut rows, format_args!("{}\t{}\n", setting.name, rendered));
    }
    let _ = unsafe { RegCloseKey(elements) };
    verdict.map(|_| rows)
}
