//! Entry-point tables, resolved once per process from `System32`.

use std::sync::{Mutex, OnceLock};
use windows::Win32::Foundation::HMODULE;
use windows::Win32::System::LibraryLoader::{
    GetProcAddress, LOAD_LIBRARY_SEARCH_SYSTEM32, LoadLibraryExW,
};
use windows::core::{PCSTR, PCWSTR, s};

use super::ffi::*;

/// A complete helper set: `load` only succeeds when every entry point resolved,
/// so no call site has to guess whether the chain is usable.
pub(crate) struct Api {
    pub(crate) wintrust: WinVerifyTrustFn,
    pub(crate) prov_data_from_state: ProvDataFromStateFn,
    pub(crate) signer_from_chain: SignerFromChainFn,
    pub(crate) cert_from_chain: CertFromChainFn,
    pub(crate) cert_name_string: CertGetNameStringFn,
}

impl Api {
    fn load() -> Option<Self> {
        let wintrust = load_module("wintrust.dll")?;
        let crypt32 = load_module("crypt32.dll")?;
        Some(Self {
            wintrust: lookup(wintrust, s!("WinVerifyTrust"))?,
            prov_data_from_state: lookup(wintrust, s!("WTHelperProvDataFromStateData"))?,
            signer_from_chain: lookup(wintrust, s!("WTHelperGetProvSignerFromChain"))?,
            cert_from_chain: lookup(wintrust, s!("WTHelperGetProvCertFromChain"))?,
            cert_name_string: lookup(crypt32, s!("CertGetNameStringW"))?,
        })
    }
}

pub(crate) fn api() -> Option<&'static Api> {
    static CACHE: OnceLock<Mutex<Option<&'static Api>>> = OnceLock::new();
    let mut slot = CACHE
        .get_or_init(|| Mutex::new(None))
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner());
    if slot.is_none() {
        *slot = Some(Box::leak(Box::new(Api::load()?)));
    }
    *slot
}

pub(crate) struct MetadataApi {
    pub(crate) query_object: CryptQueryObjectFn,
    pub(crate) message_get_param: CryptMsgGetParamFn,
    pub(crate) find_certificate: CertFindCertificateInStoreFn,
    pub(crate) free_certificate: CertFreeCertificateContextFn,
    pub(crate) close_store: CertCloseStoreFn,
    pub(crate) close_message: CryptMsgCloseFn,
    pub(crate) cert_name_string: CertGetNameStringFn,
}

impl MetadataApi {
    fn load() -> Option<Self> {
        let crypt32 = load_module("crypt32.dll")?;
        Some(Self {
            query_object: lookup(crypt32, s!("CryptQueryObject"))?,
            message_get_param: lookup(crypt32, s!("CryptMsgGetParam"))?,
            find_certificate: lookup(crypt32, s!("CertFindCertificateInStore"))?,
            free_certificate: lookup(crypt32, s!("CertFreeCertificateContext"))?,
            close_store: lookup(crypt32, s!("CertCloseStore"))?,
            close_message: lookup(crypt32, s!("CryptMsgClose"))?,
            cert_name_string: lookup(crypt32, s!("CertGetNameStringW"))?,
        })
    }
}

pub(crate) fn metadata_api() -> Option<&'static MetadataApi> {
    static CACHE: OnceLock<Mutex<Option<&'static MetadataApi>>> = OnceLock::new();
    let mut slot = CACHE
        .get_or_init(|| Mutex::new(None))
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner());
    if slot.is_none() {
        *slot = Some(Box::leak(Box::new(MetadataApi::load()?)));
    }
    *slot
}

pub(crate) fn report(status: *mut u32, value: u32) {
    if !status.is_null() {
        unsafe { std::ptr::write_unaligned(status, value) };
    }
}

/// `LoadLibraryExW` pins the module for the life of the process, which is what
/// the managed loader already did for the same two DLLs.
pub(crate) fn load_module(name: &str) -> Option<HMODULE> {
    let wide: Vec<u16> = name.encode_utf16().chain(std::iter::once(0)).collect();
    unsafe { LoadLibraryExW(PCWSTR(wide.as_ptr()), None, LOAD_LIBRARY_SEARCH_SYSTEM32) }.ok()
}

pub(crate) fn lookup<T>(module: HMODULE, name: PCSTR) -> Option<T> {
    let address = unsafe { GetProcAddress(module, name) };
    address?;
    // FARPROC carries the system ABI, which is the ABI of every entry point
    // resolved here.
    Some(unsafe { std::mem::transmute_copy(&address) })
}
