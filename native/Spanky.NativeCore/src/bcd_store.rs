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

use windows::core::{PCWSTR, PWSTR};

use windows::Win32::Foundation::{
    ERROR_FILE_NOT_FOUND, ERROR_MORE_DATA, ERROR_NO_MORE_ITEMS, ERROR_SUCCESS,
};

use windows::Win32::System::Registry::{
    RegCloseKey, RegEnumKeyExW, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_LOCAL_MACHINE,
    KEY_READ, REG_VALUE_TYPE,
};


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

mod part1;
mod part2;

#[allow(unused_imports)]
pub use part2::{current_rows};
#[cfg(test)]
mod tests;
