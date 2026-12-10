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

/// The one character a CLSID entry starts with; the shell writes nothing else
/// that names a handler here.
const CLSID_PREFIX: char = '{';

mod part1;
mod part2;

#[allow(unused_imports)]
pub(crate) use part1::{read_context_menu_rows};
#[allow(unused_imports)]
pub use part2::{read_rows};
#[cfg(test)]
mod tests;
