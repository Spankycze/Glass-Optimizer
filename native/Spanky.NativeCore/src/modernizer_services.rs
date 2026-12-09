use std::fmt::Write;

use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Foundation::{
    ERROR_FILE_NOT_FOUND, ERROR_MORE_DATA, ERROR_NO_MORE_ITEMS, ERROR_SUCCESS,
};
use windows::Win32::System::Registry::{
    RegCloseKey, RegEnumKeyExW, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_LOCAL_MACHINE,
    KEY_READ, REG_VALUE_TYPE,
};

const SERVICES: &str = r"SYSTEM\CurrentControlSet\Services";
const REG_DWORD: u32 = 4;
const START_NAME: [u16; 6] = [
    b'S' as u16,
    b'T' as u16,
    b'A' as u16,
    b'R' as u16,
    b'T' as u16,
    0,
];
const NAME_UNITS: usize = 256;
const MAX_SERVICES: usize = 65_536;

fn wide(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

fn open_root() -> Option<HKEY> {
    let path = wide(SERVICES);
    let mut key = HKEY::default();
    let status = unsafe {
        RegOpenKeyExW(
            HKEY_LOCAL_MACHINE,
            PCWSTR(path.as_ptr()),
            Some(0),
            KEY_READ,
            &mut key,
        )
    };
    (status == ERROR_SUCCESS).then_some(key)
}

fn service_state(root: HKEY, name: &[u16]) -> Option<(bool, Option<u32>)> {
    let mut path = [0u16; NAME_UNITS];
    path[..name.len()].copy_from_slice(name);
    let mut key = HKEY::default();
    let status = unsafe { RegOpenKeyExW(root, PCWSTR(path.as_ptr()), Some(0), KEY_READ, &mut key) };
    if status != ERROR_SUCCESS {
        return Some((false, None));
    }
    let mut value = 0u32;
    let mut kind = REG_VALUE_TYPE::default();
    let expected_bytes = std::mem::size_of::<u32>() as u32;
    let mut bytes = expected_bytes;
    let status = unsafe {
        RegQueryValueExW(
            key,
            PCWSTR(START_NAME.as_ptr()),
            None,
            Some(&mut kind),
            Some((&mut value as *mut u32).cast()),
            Some(&mut bytes),
        )
    };
    let _ = unsafe { RegCloseKey(key) };
    match status {
        ERROR_FILE_NOT_FOUND => Some((true, None)),
        ERROR_SUCCESS if kind.0 == REG_DWORD && bytes == expected_bytes => {
            Some((true, Some(value)))
        }
        ERROR_SUCCESS => None,
        ERROR_MORE_DATA => None,
        _ => Some((true, None)),
    }
}

fn ascii_lower(unit: u16) -> u16 {
    if (b'A' as u16..=b'Z' as u16).contains(&unit) {
        unit + 32
    } else {
        unit
    }
}

fn equals_ignore_ascii(units: &[u16], expected: &[u8]) -> bool {
    units.len() == expected.len()
        && units
            .iter()
            .zip(expected)
            .all(|(&unit, &byte)| ascii_lower(unit) == ascii_lower(u16::from(byte)))
}

fn starts_with_ignore_ascii(units: &[u16], prefix: &[u8]) -> bool {
    units.len() >= prefix.len() && equals_ignore_ascii(&units[..prefix.len()], prefix)
}

fn is_vendor_prefix(name: &[u16]) -> bool {
    starts_with_ignore_ascii(name, b"GoogleUpdaterService")
        || starts_with_ignore_ascii(name, b"GoogleUpdaterInternalService")
}

/// The fixed services the row reports, matched case-insensitively.
const TRACKED: [(&[u8], Tracked); 4] = [
    (b"lltdio", Tracked::Lltdio),
    (b"ArmouryCrateDownloadTool", Tracked::Armoury),
    (b"asus", Tracked::Asus),
    (b"AsusROGLSLService", Tracked::AsusRog),
];

/// One of the named services whose `Start` value the row echoes.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
enum Tracked {
    Lltdio,
    Armoury,
    Asus,
    AsusRog,
}

fn tracked_service(name: &[u16]) -> Option<Tracked> {
    TRACKED
        .iter()
        .find(|(needle, _)| equals_ignore_ascii(name, needle))
        .map(|(_, tracked)| *tracked)
}

/// Reads the next service key name; the outer `None` is a refusal, the inner one
/// is the end of the key.
fn next_service_name(root: HKEY, index: u32, buffer: &mut [u16]) -> Option<Option<&[u16]>> {
    let mut units = buffer.len() as u32;
    let status = unsafe {
        RegEnumKeyExW(
            root,
            index,
            Some(PWSTR(buffer.as_mut_ptr())),
            &mut units,
            None,
            None,
            None,
            None,
        )
    };
    match status {
        ERROR_NO_MORE_ITEMS => return Some(None),
        ERROR_SUCCESS => {}
        // A name longer than the buffer, or any other status, is a refusal.
        _ => return None,
    }
    let written = (units as usize).min(buffer.len());
    let end = buffer[..written]
        .iter()
        .position(|unit| *unit == 0)
        .unwrap_or(written);
    // .NET OrdinalIgnoreCase can fold non-ASCII to ASCII; defer those names.
    if end == NAME_UNITS || buffer[..end].iter().any(|unit| *unit > 0x7f) {
        return None;
    }
    Some(Some(&buffer[..end]))
}

/// Everything the row reports, gathered while the key is enumerated.
#[derive(Default)]
struct ModernizerTally {
    services: usize,
    vendor_present: u32,
    vendor_tuned: u32,
    lltdio: (bool, Option<u32>),
    armoury: (bool, Option<u32>),
    asus: (bool, Option<u32>),
    asus_rog: (bool, Option<u32>),
}

impl ModernizerTally {
    /// Counts one service key and records the state of the ones the row reports.
    fn observe(&mut self, root: HKEY, name: &[u16]) -> Option<()> {
        self.services += 1;
        if is_vendor_prefix(name) {
            self.vendor_present += 1;
            let (_, start) = service_state(root, name)?;
            if start == Some(3) {
                self.vendor_tuned += 1;
            }
            return Some(());
        }
        match tracked_service(name) {
            Some(Tracked::Lltdio) => self.lltdio = service_state(root, name)?,
            Some(Tracked::Armoury) => self.armoury = service_state(root, name)?,
            Some(Tracked::Asus) => self.asus = service_state(root, name)?,
            Some(Tracked::AsusRog) => self.asus_rog = service_state(root, name)?,
            None => {}
        }
        Some(())
    }

    /// Folds the two ASUS services into the vendor counters.
    fn fold_asus(&mut self) {
        self.vendor_present += u32::from(self.asus.0) + u32::from(self.asus_rog.0);
        self.vendor_tuned +=
            u32::from(self.asus.1 == Some(3)) + u32::from(self.asus_rog.1 == Some(3));
    }
}

/// The five-column row: lltdio tuned, Armoury present, Armoury on demand, vendor
/// present, vendor tuned.
fn tally_row(tally: &ModernizerTally) -> String {
    let mut text = String::with_capacity(32);
    let _ = writeln!(
        text,
        "{}	{}	{}	{}	{}",
        u8::from(tally.lltdio.0 && tally.lltdio.1 == Some(3)),
        u8::from(tally.armoury.0),
        u8::from(tally.armoury.0 && tally.armoury.1 == Some(4)),
        tally.vendor_present,
        tally.vendor_tuned,
    );
    text
}

pub fn state_text() -> Option<String> {
    let root = open_root()?;
    let mut buffer = [0u16; NAME_UNITS];
    let mut tally = ModernizerTally::default();

    let result = (|| {
        let mut index = 0u32;
        loop {
            let Some(name) = next_service_name(root, index, &mut buffer)? else {
                return Some(());
            };
            tally.observe(root, name)?;
            index += 1;
            if tally.services > MAX_SERVICES {
                return None;
            }
        }
    })();
    let _ = unsafe { RegCloseKey(root) };
    result?;

    tally.fold_asus();
    Some(tally_row(&tally))
}

#[cfg(test)]
mod tests;
