//! The `bcdedit /enum {current}` questions the app asks, answered from the
//! Boot Configuration Data store hive instead of a child process.
//!
//! `bcdedit.exe` is the last primary read that runs as a process, and every
//! caller of it wants exactly one thing: whether a named setting still exists
//! in the object `{current}` and what it says. Those settings are ordinary
//! registry values under `HKLM\BCD00000000\Objects\{guid}\Elements\{id}`, which
//! the elevated process may read directly.
//!
//! What is deliberately *not* reproduced here is the tool's text. A faithful
//! rendering would have to turn the binary device elements into `partition=C:`
//! (disk signature to volume to drive letter, which changes when a disk is
//! added), substitute the object aliases `{current}`/`{bootloadersettings}`, and
//! continue multi-valued elements on indented lines. None of that is asked, and
//! every piece of it is a place where a wrong guess would look like a right
//! answer, so those element ids are simply absent from the table below.
//!
//! The remaining risk is the opposite one: an element id means different things
//! to different object types. `0x21000001` is `osdevice` for a boot application
//! but `filedevice` for a resume application, and `0x22000002` is `systemroot`
//! there but `filepath` here. The table therefore only carries ids whose name
//! holds for every object type, and the answer is refused outright unless the
//! target object really is a boot application, which is what `{current}` is on
//! every Windows installation this tweak runs on.
//!
//! Absence is a proven answer, not an omission: a row set is returned only when
//! the enumeration of the object's elements completed, so a name missing from
//! the rows is a name the store does not carry. Anything that stops short -
//! a closed hive, an unresolved `{current}`, a payload whose length contradicts
//! its type - yields no verdict and the caller runs the tool.

use windows::Win32::Foundation::{
    ERROR_FILE_NOT_FOUND, ERROR_MORE_DATA, ERROR_NO_MORE_ITEMS, ERROR_SUCCESS,
};
use windows::Win32::System::Registry::{
    HKEY, HKEY_LOCAL_MACHINE, KEY_READ, REG_VALUE_TYPE, RegCloseKey, RegEnumKeyExW, RegOpenKeyExW,
    RegQueryValueExW,
};
use windows::core::{PCWSTR, PWSTR};

/// The hive the firmware maps the active store into, and the object folder
/// inside it. The hive only exists for an elevated reader, which the
/// application manifest requires anyway.
const OBJECTS: &str = "BCD00000000\\Objects";

/// `Description\Type` of the object `bcdedit` calls `{bootmgr}`.
const TYPE_BOOT_MANAGER: u32 = 0x1010_0002;
/// `Description\Type` of a boot application, i.e. a Windows Boot Loader object.
const TYPE_BOOT_APPLICATION: u32 = 0x1020_0003;
/// The element that names the object to boot, and the one that defines
/// `{current}`. `bcdedit` prints its value back as the alias.
const ID_DEFAULT: u32 = 0x2400_0001;

const KIND_SZ: u32 = 1;
const KIND_EXPAND_SZ: u32 = 2;
const KIND_BINARY: u32 = 3;
const KIND_DWORD: u32 = 4;
const KIND_MULTI_SZ: u32 = 7;

/// Widest element name the store uses, so enumeration does not start by
/// zeroing the legal 255-character maximum for every one of the objects.
const NAME_UNITS: usize = 64;

/// Refuse rather than truncate: a store with more objects than this is not one
/// this file can claim to have enumerated.
const MAX_CHILDREN: usize = 4096;

/// How a boot-application element is spelled in the tool's output.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Format {
    /// `REG_SZ` text, printed verbatim.
    Text,
    /// One `REG_BINARY` byte, `0` for `No` and `1` for `Yes`.
    Boolean,
    /// Eight little-endian bytes printed as `0x…`.
    Hex,
    /// Eight little-endian bytes printed through a name table; a value outside
    /// the table has no spelling here and therefore no verdict.
    Token(&'static [(u64, &'static str)]),
}

/// One setting name, the element id that carries it, and how to spell it.
#[derive(Clone, Copy, Debug)]
pub struct Setting {
    pub id: u32,
    pub name: &'static str,
    pub format: Format,
}

/// The settings this file is willing to name, ordered by name. Three of them
/// are what the application asks (`hypervisorlaunchtype`, `disabledynamictick`,
/// `useplatformclock`); the rest carry the element kinds - text, boolean,
/// integer, token - so the same read is provable against the live tool over the
/// whole object rather than only over the one setting in use.
///
/// An id whose spelling the probe could not pair against the tool is not listed:
/// `bootems`, `detecthal`, `displaymessage`, `targetname` and `winpe` are absent
/// from this store, and a name taken on faith is a wrong name no one would
/// notice until a machine has the element set.
pub const SETTINGS: [Setting; 11] = [
    Setting {
        id: 0x1700_0077,
        name: "allowedinmemorysettings",
        format: Format::Hex,
    },
    Setting {
        id: 0x2500_00c2,
        name: "bootmenupolicy",
        format: Format::Token(&[(0, "Legacy"), (1, "Standard")]),
    },
    Setting {
        id: 0x2600_00a5,
        name: "disabledynamictick",
        format: Format::Boolean,
    },
    Setting {
        id: 0x1200_0004,
        name: "description",
        format: Format::Text,
    },
    Setting {
        id: 0x2500_00f0,
        name: "hypervisorlaunchtype",
        format: Format::Token(&[(0, "Off"), (1, "Auto")]),
    },
    Setting {
        id: 0x1600_0060,
        name: "isolatedcontext",
        format: Format::Boolean,
    },
    Setting {
        id: 0x1200_0005,
        name: "locale",
        format: Format::Text,
    },
    Setting {
        id: 0x2500_0020,
        name: "nx",
        format: Format::Token(&[
            (0, "OptIn"),
            (1, "OptOut"),
            (2, "AlwaysOn"),
            (3, "AlwaysOff"),
        ]),
    },
    Setting {
        id: 0x1200_0002,
        name: "path",
        format: Format::Text,
    },
    Setting {
        id: 0x1600_0009,
        name: "recoveryenabled",
        format: Format::Boolean,
    },
    Setting {
        id: 0x2600_00a2,
        name: "useplatformclock",
        format: Format::Boolean,
    },
];

fn wide(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

fn open(subkey: &str) -> Option<HKEY> {
    let name = wide(subkey);
    let mut key = HKEY::default();
    if unsafe {
        RegOpenKeyExW(
            HKEY_LOCAL_MACHINE,
            PCWSTR(name.as_ptr()),
            Some(0),
            KEY_READ,
            &mut key,
        )
    } != ERROR_SUCCESS
    {
        return None;
    }
    Some(key)
}

/// Opens below an already-held key instead of re-walking the path from the hive
/// root, which is both fewer kernel transitions and independent of the hive's
/// own name.
fn open_below(parent: HKEY, subkey: &str) -> Option<HKEY> {
    let name = wide(subkey);
    let mut key = HKEY::default();
    if unsafe { RegOpenKeyExW(parent, PCWSTR(name.as_ptr()), Some(0), KEY_READ, &mut key) }
        != ERROR_SUCCESS
    {
        return None;
    }
    Some(key)
}

/// Every child name of `parent`, or `None` when the enumeration did not finish.
fn children(parent: HKEY) -> Option<Vec<String>> {
    let mut names = Vec::new();
    let mut buffer = vec![0u16; NAME_UNITS];
    let mut index: u32 = 0;
    loop {
        let mut units = buffer.len() as u32;
        let status = unsafe {
            RegEnumKeyExW(
                parent,
                index,
                Some(PWSTR(buffer.as_mut_ptr())),
                &mut units,
                None,
                None,
                None,
                None,
            )
        };
        if status == ERROR_NO_MORE_ITEMS {
            return Some(names);
        }
        if status == ERROR_MORE_DATA {
            let needed = (units as usize).saturating_add(1);
            if needed > 256 {
                return None;
            }
            buffer.resize(needed, 0);
            continue;
        }
        if status != ERROR_SUCCESS {
            return None;
        }
        let written = (units as usize).min(buffer.len());
        let end = buffer[..written]
            .iter()
            .position(|unit| *unit == 0)
            .unwrap_or(written);
        names.push(String::from_utf16_lossy(&buffer[..end]));
        index += 1;
        if names.len() > MAX_CHILDREN {
            return None;
        }
    }
}

/// The `Element` value of a key, as the type and the raw bytes it carries.
///
/// `Some(None)` means the value is genuinely not there, which is how a missing
/// element is distinguished from one that could not be read.
fn read_value(key: HKEY, name: &str) -> Option<Option<(u32, Vec<u8>)>> {
    let wide_name = wide(name);
    let mut data = vec![0u8; 128];
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = 0u32;
    let mut status = ERROR_SUCCESS;
    for attempt in 0..3u32 {
        bytes = data.len() as u32;
        kind = REG_VALUE_TYPE::default();
        status = unsafe {
            RegQueryValueExW(
                key,
                PCWSTR(wide_name.as_ptr()),
                None,
                Some(&mut kind),
                Some(data.as_mut_ptr()),
                Some(&mut bytes),
            )
        };
        if status != ERROR_MORE_DATA {
            break;
        }
        let needed = (bytes as usize).saturating_add(1);
        if needed > 64 * 1024 || attempt == 2 {
            return None;
        }
        data.resize(needed, 0);
    }
    if status == ERROR_FILE_NOT_FOUND {
        return Some(None);
    }
    if status != ERROR_SUCCESS {
        return None;
    }
    let taken = (bytes as usize).min(data.len());
    data.truncate(taken);
    Some(Some((kind.0, data)))
}

fn object_type(parent: HKEY, object: &str) -> Option<u32> {
    let key = open_below(parent, &format!("{object}\\Description"))?;
    let value = read_value(key, "Type");
    let _ = unsafe { RegCloseKey(key) };
    let (kind, data) = value??;
    if kind != KIND_DWORD || data.len() != 4 {
        return None;
    }
    Some(u32::from_le_bytes([data[0], data[1], data[2], data[3]]))
}

/// UTF-16 text with the terminating NULs removed, refusing an odd length.
fn text_of(bytes: &[u8]) -> Option<String> {
    if !bytes.len().is_multiple_of(2) {
        return None;
    }
    let mut units: Vec<u16> = bytes
        .as_chunks::<2>()
        .0
        .iter()
        .map(|pair| u16::from_le_bytes([pair[0], pair[1]]))
        .collect();
    while units.last() == Some(&0) {
        units.pop();
    }
    Some(String::from_utf16_lossy(&units))
}

/// One `MULTI_SZ` element, refusing the empty and the multi-valued ones because
/// the tool spells those across several lines.
fn single_of(bytes: &[u8]) -> Option<String> {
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

fn number_of(bytes: &[u8]) -> Option<u64> {
    if bytes.len() != 8 {
        return None;
    }
    Some(u64::from_le_bytes(bytes.try_into().ok()?))
}

/// Renders one element the way `bcdedit` would print it, or `None` when the
/// payload does not match the shape the setting's id promises.
fn render(setting: Setting, kind: u32, bytes: &[u8]) -> Option<String> {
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
fn resolve_current(objects: HKEY) -> Option<String> {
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
fn read_element(elements: &HKEY, id: &str) -> Option<Option<(u32, Vec<u8>)>> {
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

fn rows_below(objects: HKEY) -> Option<String> {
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

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn ids_and_names_are_unique() {
        for first in SETTINGS.iter() {
            assert_eq!(
                SETTINGS.iter().filter(|other| other.id == first.id).count(),
                1,
                "{}",
                first.name
            );
            assert_eq!(
                SETTINGS
                    .iter()
                    .filter(|other| other.name == first.name)
                    .count(),
                1,
                "{}",
                first.name
            );
        }
    }

    /// The element id records its own type in the fifth nibble, and a row whose
    /// format disagrees with that nibble would be a name invented for a value
    /// the store never holds in that shape.
    #[test]
    fn every_format_matches_its_element_class() {
        for setting in SETTINGS.iter() {
            let class = (setting.id >> 24) & 0x0f;
            let legal = match setting.format {
                Format::Text => class == 2,
                Format::Boolean => class == 6,
                Format::Hex | Format::Token(_) => class == 5 || class == 7,
            };
            assert!(
                legal,
                "{} has class {class:x} and format {:?}",
                setting.name, setting.format
            );
        }
    }

    #[test]
    fn the_settings_the_app_asks_about_are_covered() {
        for name in [
            "hypervisorlaunchtype",
            "disabledynamictick",
            "useplatformclock",
        ] {
            assert!(
                SETTINGS.iter().any(|setting| setting.name == name),
                "{name}"
            );
        }
    }

    /// The ids whose spelling the tool derives from the object, the volume or a
    /// multi-line list must stay out of the table, because answering them wrong
    /// would look exactly like answering them right.
    #[test]
    fn ambiguous_elements_are_not_covered() {
        for id in [
            0x1100_0001u32,
            0x2100_0001,
            0x2200_0002,
            0x1400_0006,
            0x1400_0008,
            0x2300_0003,
            0x2400_0001,
            0x3100_0003,
            0x3200_0004,
        ] {
            assert!(!SETTINGS.iter().any(|s| s.id == id), "{id:x}");
        }
    }

    #[test]
    fn payloads_render_as_the_tool_spells_them() {
        let setting = Setting {
            id: 0x1600_0009,
            name: "recoveryenabled",
            format: Format::Boolean,
        };
        assert_eq!(render(setting, KIND_BINARY, &[0]).as_deref(), Some("No"));
        assert_eq!(render(setting, KIND_BINARY, &[1]).as_deref(), Some("Yes"));
        assert_eq!(render(setting, KIND_BINARY, &[2]), None);
        assert_eq!(render(setting, KIND_BINARY, &[1, 0]), None);
        assert_eq!(render(setting, KIND_SZ, &[1, 0]), None);

        let hex = Setting {
            id: 0x1700_0077,
            name: "allowedinmemorysettings",
            format: Format::Hex,
        };
        assert_eq!(
            render(hex, KIND_BINARY, &[0x75, 0x00, 0x00, 0x15, 0, 0, 0, 0]).as_deref(),
            Some("0x15000075")
        );

        let nx = Setting {
            id: 0x2500_0020,
            name: "nx",
            format: Format::Token(&[
                (0, "OptIn"),
                (1, "OptOut"),
                (2, "AlwaysOn"),
                (3, "AlwaysOff"),
            ]),
        };
        assert_eq!(
            render(nx, KIND_BINARY, &[0, 0, 0, 0, 0, 0, 0, 0]).as_deref(),
            Some("OptIn")
        );
        assert_eq!(render(nx, KIND_BINARY, &[9, 0, 0, 0, 0, 0, 0, 0]), None);

        let path = Setting {
            id: 0x1200_0002,
            name: "path",
            format: Format::Text,
        };
        let stored: Vec<u8> = "\\WINDOWS"
            .encode_utf16()
            .flat_map(|unit| unit.to_le_bytes())
            .collect();
        assert_eq!(render(path, KIND_SZ, &stored).as_deref(), Some("\\WINDOWS"));
        let terminated: Vec<u8> = "\\windows\0"
            .encode_utf16()
            .flat_map(|unit| unit.to_le_bytes())
            .collect();
        assert_eq!(
            render(path, KIND_SZ, &terminated).as_deref(),
            Some("\\windows")
        );
    }

    #[test]
    fn a_multi_valued_element_has_no_single_spelling() {
        let one: Vec<u8> = "{6efb52bf-1766-41db-a6b3-0ee5eff72bd7}\0"
            .encode_utf16()
            .flat_map(|unit| unit.to_le_bytes())
            .collect();
        assert_eq!(
            single_of(&one).as_deref(),
            Some("{6efb52bf-1766-41db-a6b3-0ee5eff72bd7}")
        );
        let mut two = one.clone();
        two.extend(
            "{7ff607e0-4395-11db-b0de-0800200c9a66}\0"
                .encode_utf16()
                .flat_map(|unit| unit.to_le_bytes()),
        );
        assert_eq!(single_of(&two), None);
        assert_eq!(single_of(&[0, 0]), None);
    }
}
