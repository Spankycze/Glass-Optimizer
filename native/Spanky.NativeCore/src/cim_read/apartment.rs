use windows::core::{BSTR, GUID, PCWSTR};
use windows::Win32::System::Com::{
    CoCreateInstance, CoInitializeEx, CoInitializeSecurity, CoSetProxyBlanket, CoUninitialize,
};
use windows::Win32::System::Com::{
    CLSCTX_INPROC_SERVER, COINIT_MULTITHREADED, EOAC_NONE, RPC_C_AUTHN_LEVEL_DEFAULT,
    RPC_C_IMP_LEVEL_IMPERSONATE,
};
use windows::Win32::System::Wmi::{IWbemContext, IWbemLocator, IWbemServices};

const CLSID_WBEM_LOCATOR: GUID = GUID::from_u128(0x4590_f811_1d3a_11d0_891f_00aa_004b_2e24);

pub(crate) const S_OK: i32 = 0;

pub(crate) const S_FALSE: i32 = 1;

const RPC_E_CHANGED_MODE: i32 = 0x8001_0106u32 as i32;

/// `RPC_C_AUTHN_DEFAULT` and `RPC_C_AUTHZ_NONE`; they live in the
/// `Win32_System_Rpc` feature this crate does not enable.
const RPC_C_AUTHN_DEFAULT: u32 = 0xFFFF_FFFF;

const RPC_C_AUTHZ_NONE: u32 = 0;

/// `WBEM_S_TIMEDOUT`, which `IEnumWbemClassObject::Next` reports as a success
/// code when the current window closed without another row.
pub(crate) const WBEM_S_TIMEDOUT: i32 = 0x40004;

/// Mirrors the enumeration options the managed probe used before this port:
/// forward-only, blocking, 2 second timeout.
pub(crate) const QUERY_TIMEOUT_MS: i32 = 2_000;

/// Guard that leaves the apartment initialized unless this call created it.
pub(crate) struct ComApartment {
    owned: bool,
}

impl ComApartment {
    pub(crate) fn initialize() -> Option<Self> {
        let code = unsafe { CoInitializeEx(None, COINIT_MULTITHREADED) }.0;
        let owned = match code {
            S_OK => true,
            // Already initialized by the CLR or another component; do not uninit.
            S_FALSE | RPC_E_CHANGED_MODE => false,
            _ => return None,
        };
        // WMI providers need the client token, so the process blanket must allow
        // impersonation. The blanket can only be set after the apartment is
        // initialized, and an earlier component that set it wins; a missing
        // impersonation level shows up later as WBEM_E_ACCESS_DENIED, which this
        // module reports as "unknown".
        static PROCESS_BLANKET: std::sync::Once = std::sync::Once::new();
        PROCESS_BLANKET.call_once(|| unsafe {
            _ = CoInitializeSecurity(
                None,
                -1,
                None,
                None,
                RPC_C_AUTHN_LEVEL_DEFAULT,
                RPC_C_IMP_LEVEL_IMPERSONATE,
                None,
                EOAC_NONE,
                None,
            );
        });
        Some(Self { owned })
    }
}

impl Drop for ComApartment {
    fn drop(&mut self) {
        if self.owned {
            unsafe { CoUninitialize() };
        }
    }
}

pub(crate) fn wide_null_terminated(value: &str) -> Vec<u16> {
    let mut buffer: Vec<u16> = value.encode_utf16().collect();
    buffer.push(0);
    buffer
}

pub(crate) fn connect(namespace: &str) -> Option<IWbemServices> {
    let locator: IWbemLocator =
        match unsafe { CoCreateInstance(&CLSID_WBEM_LOCATOR, None, CLSCTX_INPROC_SERVER) } {
            Ok(locator) => locator,
            Err(_) => return None,
        };
    let path = BSTR::from(namespace);
    let empty = BSTR::new();
    let services = unsafe {
        locator.ConnectServer(
            &path,
            &empty,
            &empty,
            &empty,
            0,
            &empty,
            None::<&IWbemContext>,
        )
    }
    .ok()?;
    // A XAML/WinRT host process already owns the process blanket, and that one
    // does not allow impersonation. The connection still opens, but every
    // provider call afterwards comes back WBEM_E_ACCESS_DENIED, so the level has
    // to be set on this proxy. A console host that let us install the blanket
    // keeps working because the proxy setting matches it.
    unsafe {
        _ = CoSetProxyBlanket(
            &services,
            RPC_C_AUTHN_DEFAULT,
            RPC_C_AUTHZ_NONE,
            PCWSTR::null(),
            RPC_C_AUTHN_LEVEL_DEFAULT,
            RPC_C_IMP_LEVEL_IMPERSONATE,
            None,
            EOAC_NONE,
        );
    }
    Some(services)
}
