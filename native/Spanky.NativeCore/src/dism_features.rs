use std::ffi::c_void;
use std::fmt::Write as _;
use std::sync::{Mutex, OnceLock};
use windows::core::{s, HRESULT, PCSTR, PCWSTR};
use windows::Win32::Foundation::HMODULE;
use windows::Win32::System::LibraryLoader::{
    GetProcAddress, LoadLibraryExW, LOAD_LIBRARY_SEARCH_SYSTEM32,
};

const FEATURES: [&str; 4] = [
    "Microsoft-Hyper-V-All",
    "VirtualMachinePlatform",
    "HypervisorPlatform",
    "SMB1Protocol",
];
const UNKNOWN_FEATURE: i32 = 0x800F_080C_u32 as i32;

#[repr(C, packed(1))]
struct DismFeatureInfo {
    feature_name: *const u16,
    feature_state: i32,
    display_name: *const u16,
    description: *const u16,
    restart_required: i32,
    custom_property: *const c_void,
    custom_property_count: u32,
}

type Initialize = unsafe extern "system" fn(i32, PCWSTR, PCWSTR) -> HRESULT;
type OpenSession = unsafe extern "system" fn(PCWSTR, PCWSTR, PCWSTR, *mut u32) -> HRESULT;
type CloseSession = unsafe extern "system" fn(u32) -> HRESULT;
type GetFeatureInfo =
    unsafe extern "system" fn(u32, PCWSTR, PCWSTR, i32, *mut *mut DismFeatureInfo) -> HRESULT;
type Delete = unsafe extern "system" fn(*mut c_void) -> HRESULT;

#[derive(Clone, Copy)]
struct Api {
    initialize: Initialize,
    open_session: OpenSession,
    close_session: CloseSession,
    get_feature_info: GetFeatureInfo,
    delete: Delete,
}

fn wide(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

fn symbol<T: Copy>(module: HMODULE, name: PCSTR) -> Option<T> {
    let address = unsafe { GetProcAddress(module, name) };
    address?;
    Some(unsafe { std::mem::transmute_copy(&address) })
}

fn load() -> Option<Api> {
    let wide_module = wide("DismAPI.dll");
    let module = unsafe {
        LoadLibraryExW(
            PCWSTR(wide_module.as_ptr()),
            None,
            LOAD_LIBRARY_SEARCH_SYSTEM32,
        )
    }
    .ok()?;
    Some(Api {
        initialize: symbol(module, s!("DismInitialize"))?,
        open_session: symbol(module, s!("DismOpenSession"))?,
        close_session: symbol(module, s!("DismCloseSession"))?,
        get_feature_info: symbol(module, s!("DismGetFeatureInfo"))?,
        delete: symbol(module, s!("DismDelete"))?,
    })
}

fn api() -> Option<Api> {
    static CACHE: OnceLock<Option<Api>> = OnceLock::new();
    *CACHE.get_or_init(load)
}

fn initialize(api: Api) -> bool {
    static STATUS: OnceLock<HRESULT> = OnceLock::new();
    STATUS
        .get_or_init(|| unsafe { (api.initialize)(0, PCWSTR::null(), PCWSTR::null()) })
        .is_ok()
}

fn read_features(api: Api, session: u32) -> Option<String> {
    let mut output = String::new();
    for name in FEATURES {
        let wide_name = wide(name);
        let mut info = std::ptr::null_mut();
        let status = unsafe {
            (api.get_feature_info)(
                session,
                PCWSTR(wide_name.as_ptr()),
                PCWSTR::null(),
                0,
                &mut info,
            )
        };
        if status.is_err() {
            if name == "Microsoft-Hyper-V-All" && status.0 == UNKNOWN_FEATURE {
                continue;
            }
            return None;
        }
        if info.is_null() {
            return None;
        }
        let state = unsafe { std::ptr::addr_of!((*info).feature_state).read_unaligned() };
        let _ = unsafe { (api.delete)(info.cast()) };
        if !(0..=7).contains(&state) {
            return None;
        }
        let install_state = if matches!(state, 4 | 5) { 1 } else { 2 };
        let _ = writeln!(output, "{name}\t{install_state}");
    }
    Some(output)
}

pub fn optional_feature_states_tsv() -> Option<String> {
    let api = api()?;
    if !initialize(api) {
        return None;
    }
    static LOCK: Mutex<()> = Mutex::new(());
    let _guard = LOCK.lock().unwrap_or_else(|poisoned| poisoned.into_inner());
    let wide_online = wide("DISM_{53BFAE52-B167-4E2F-A258-0A37B57FF845}");
    let mut session = 0u32;
    let status = unsafe {
        (api.open_session)(
            PCWSTR(wide_online.as_ptr()),
            PCWSTR::null(),
            PCWSTR::null(),
            &mut session,
        )
    };
    if status.is_err() {
        return None;
    }
    let result = read_features(api, session);
    let _ = unsafe { (api.close_session)(session) };
    result
}
