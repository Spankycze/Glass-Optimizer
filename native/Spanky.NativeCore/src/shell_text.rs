//! Shell indirect strings resolved through the shell's own loader.
//!
//! The deployment service caches each package's display name in the per-user
//! AppModel Repository. Store apps get the literal text there, while system
//! apps get the indirect grammar (`@{<package-id>?ms-resource://…}`) that only
//! the shell knows how to expand. `SHLoadIndirectString` expands exactly that
//! grammar, so the answer costs one call instead of marshalling a package
//! object and walking its resource map.
//!
//! The module is loaded explicitly from `System32` and the entry point is
//! resolved by name, so a stray copy in the working directory can never be
//! picked up.

use std::ffi::c_void;
use std::sync::{Mutex, OnceLock};
use windows::core::{s, HRESULT, PCWSTR, PWSTR};
use windows::Win32::System::LibraryLoader::{
    GetProcAddress, LoadLibraryExW, LOAD_LIBRARY_SEARCH_SYSTEM32,
};

/// Indirect strings the shell expands for display carry a package id and a
/// resource name; two kilounits is beyond any real app display name and still
/// costs nothing to zero once per call.
const OUT_UNITS: usize = 2048;

type LoadIndirectString =
    unsafe extern "system" fn(PCWSTR, PWSTR, i32, *mut *mut c_void) -> HRESULT;

fn api() -> Option<LoadIndirectString> {
    static CACHE: OnceLock<Mutex<Option<LoadIndirectString>>> = OnceLock::new();
    let mut slot = CACHE
        .get_or_init(|| Mutex::new(None))
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner());
    if slot.is_none() {
        *slot = load();
    }
    *slot
}

/// `LoadLibraryExW` pins the module for the life of the process, which is what
/// the managed loader already did for the same system DLLs.
fn load() -> Option<LoadIndirectString> {
    let wide_module: Vec<u16> = "shlwapi.dll"
        .encode_utf16()
        .chain(std::iter::once(0))
        .collect();
    let module = unsafe {
        LoadLibraryExW(
            PCWSTR(wide_module.as_ptr()),
            None,
            LOAD_LIBRARY_SEARCH_SYSTEM32,
        )
    }
    .ok()?;
    let address = unsafe { GetProcAddress(module, s!("SHLoadIndirectString")) };
    address?;
    // FARPROC carries the system ABI, which is the ABI of this entry point.
    Some(unsafe { std::mem::transmute_copy(&address) })
}

/// Expands `source` when the shell recognises its indirect grammar, and answers
/// `None` for anything it refuses so the caller keeps its own reading. A result
/// that filled the whole buffer is treated as no answer too: a truncated name
/// would look like a real one.
pub fn resolve(source: &str) -> Option<String> {
    if !source.starts_with('@') {
        return None;
    }
    let entry = api()?;
    let wide_source: Vec<u16> = source.encode_utf16().chain(std::iter::once(0)).collect();
    let mut buffer = vec![0u16; OUT_UNITS];
    let status = unsafe {
        entry(
            PCWSTR(wide_source.as_ptr()),
            PWSTR(buffer.as_mut_ptr()),
            OUT_UNITS as i32,
            std::ptr::null_mut(),
        )
    };
    if status.is_err() {
        return None;
    }
    let end = buffer.iter().position(|unit| *unit == 0)?;
    if end == 0 || end + 1 == OUT_UNITS {
        return None;
    }
    Some(String::from_utf16_lossy(&buffer[..end]))
}
