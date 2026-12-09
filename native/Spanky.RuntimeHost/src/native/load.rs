use std::ffi::{c_void, CString};
use std::io;
use std::os::windows::ffi::OsStrExt;
use std::path::{Path, PathBuf};
use std::ptr::NonNull;

use windows::core::PCWSTR;
use windows::Win32::Foundation::{FreeLibrary, HMODULE};
use windows::Win32::System::LibraryLoader::{
    GetProcAddress, LoadLibraryExW, LOAD_LIBRARY_SEARCH_DEFAULT_DIRS,
    LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR,
};

use super::exports::*;
use super::*;

impl NativeCore {
    pub fn load() -> io::Result<Self> {
        Self::load_from(&native_core_path()?)
    }

    pub fn load_from(path: &Path) -> io::Result<Self> {
        let module = load_module(path)?;
        let loaded = Self::from_module(module);
        if loaded.is_err() {
            // SAFETY: The module was loaded here and nothing owns it yet.
            let _ = unsafe { FreeLibrary(module) };
        }
        loaded
    }

    /// Resolves every export first, then the ABI floor, so a stale DLL is
    /// rejected before any function pointer is stored.
    fn from_module(module: HMODULE) -> io::Result<Self> {
        let interface = Interface::load(module)?;
        let watchdog = WatchdogExports::load(module)?;
        let fan = FanExports::load(module)?;
        let smart = SmartExports::load(module)?;
        let learning = SmartLearningExports::load(module)?;
        let tasks = TaskExports::load(module)?;
        let version = checked_abi_version(interface.version)?;
        let power = power::Functions::load(module)?;
        let process = process::Functions::load(module)?;
        Ok(Self {
            _module: module.0 as usize,
            version,
            should_run: interface.should_run,
            find_hid: interface.find_hid,
            lianli_read: interface.lianli_read,
            shutdown_nvml: interface.shutdown_nvml,
            watchdog_should_restart: watchdog.should_restart,
            watchdog_periodic_due: watchdog.periodic_due,
            watchdog_matches_start: watchdog.matches_start,
            watchdog_heartbeat_fresh: watchdog.heartbeat_fresh,
            fan_curve: fan.curve,
            fan_target: fan.target,
            ai_fan_bias: fan.ai_bias,
            ai_fan_target: fan.ai_target,
            ai_fan_average: fan.ai_average,
            smart_tick: smart.tick,
            smart_adjust_target: smart.adjust_target,
            smart_confidence_telemetry: smart.confidence_telemetry,
            smart_confidence_stability: smart.confidence_stability,
            smart_trend: smart.trend,
            smart_direction: smart.direction,
            smart_action: smart.action,
            smart_log_due: smart.log_due,
            smart_baseline_eligible: smart.baseline_eligible,
            smart_learn: learning.learn,
            smart_model_update: learning.model_update,
            smart_sanitize: learning.sanitize,
            smart_workload_key: learning.workload_key,
            smart_average_rpm: learning.average_rpm,
            smart_blocker: learning.blocker,
            smart_persist_due: learning.persist_due,
            register_task_from_xml: tasks.register,
            delete_task: tasks.delete,
            get_task_state: tasks.state,
            get_task_xml: tasks.xml,
            power,
            process,
        })
    }

    pub(crate) fn export<T: Copy>(&self, name: &str) -> io::Result<T> {
        symbol::<T>(
            HMODULE(self._module as *mut c_void),
            &format!("spanky_{name}"),
        )
        .ok_or_else(|| missing(&format!("spanky_{name}")))
    }

    pub fn version(&self) -> u32 {
        self.version
    }
}

pub(super) fn load_module(path: &Path) -> io::Result<HMODULE> {
    let wide: Vec<u16> = path.as_os_str().encode_wide().chain(Some(0)).collect();
    // SAFETY: The path is NUL-terminated UTF-16 and the flags only narrow the
    // search directories; the module is owned by the returned handle.
    unsafe {
        LoadLibraryExW(
            PCWSTR(wide.as_ptr()),
            None,
            LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS,
        )
    }
    .map_err(crate::win32_error::io_error)
}

pub(super) fn checked_abi_version(version: NativeVersion) -> io::Result<u32> {
    // SAFETY: The export takes no arguments and reports its own ABI number.
    let version = unsafe { version() };
    if version < MIN_ABI {
        return Err(io::Error::new(
            io::ErrorKind::Unsupported,
            format!("NativeCore ABI 0x{version:08X} is below 0x{MIN_ABI:08X}"),
        ));
    }
    Ok(version)
}

impl Drop for NativeCore {
    fn drop(&mut self) {
        self.shutdown_nvml();
        // SAFETY: Handle je vlastněn touto instancí a exporty se po drop nepoužívají.
        let _ = unsafe { FreeLibrary(HMODULE(self._module as *mut c_void)) };
    }
}

fn native_core_path() -> io::Result<PathBuf> {
    if let Some(path) = std::env::var_os("SPANKY_NATIVE_CORE_PATH") {
        return Ok(PathBuf::from(path));
    }
    let executable = std::env::current_exe()?;
    let parent = executable.parent().ok_or_else(|| {
        io::Error::new(io::ErrorKind::NotFound, "RuntimeHost executable directory")
    })?;
    Ok(parent.join("Spanky.NativeCore.dll"))
}

pub(super) fn wide(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(Some(0)).collect()
}

pub(super) fn missing(name: &str) -> io::Error {
    io::Error::new(
        io::ErrorKind::NotFound,
        format!("missing NativeCore export {name}"),
    )
}

pub(super) fn symbol<T: Copy>(module: HMODULE, name: &str) -> Option<T> {
    let name = CString::new(name).ok()?;
    let proc = unsafe { GetProcAddress(module, windows::core::PCSTR(name.as_ptr().cast())) };
    let proc = NonNull::new(proc? as *mut c_void)?;
    // SAFETY: GetProcAddress vrátil platnou adres exportu daného jména; T je
    // v tomto modulu deklarovaný funkční ukazatel stejné velikosti.
    Some(unsafe { std::mem::transmute_copy(&proc) })
}
