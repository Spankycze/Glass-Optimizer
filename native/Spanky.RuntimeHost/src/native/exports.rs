//! NativeCore export table: the ABI version, symbol lookup and the helpers
//! every export wrapper shares.

use std::ffi::{c_void, CString};
use std::io;
use std::ptr::NonNull;

use windows::Win32::Foundation::HMODULE;
use windows::Win32::System::LibraryLoader::GetProcAddress;

pub const MIN_ABI: u32 = 0x000D_6E00;

pub(super) fn symbol<T: Copy>(module: HMODULE, name: &str) -> Option<T> {
    let name = CString::new(name).ok()?;
    let proc = unsafe { GetProcAddress(module, windows::core::PCSTR(name.as_ptr().cast())) };
    let proc = NonNull::new(proc? as *mut c_void)?;
    // SAFETY: GetProcAddress vrátil platnou adres exportu daného jména; T je
    // v tomto modulu deklarovaný funkční ukazatel stejné velikosti.
    Some(unsafe { std::mem::transmute_copy(&proc) })
}

pub(super) fn missing(name: &str) -> io::Error {
    io::Error::new(
        io::ErrorKind::NotFound,
        format!("missing NativeCore export {name}"),
    )
}

pub(super) fn wide(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(Some(0)).collect()
}
