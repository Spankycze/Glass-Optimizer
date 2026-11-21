//! Optional NVIDIA driver telemetry read through `nvml.dll`.
//!
//! The library is loaded explicitly from `System32` so a stray copy in the
//! working directory can never be picked up, and every entry point is resolved
//! by its versioned name exactly like the .NET fallback declared them. The
//! probe cooldown, cached device handle and stale-handle recovery live here so
//! the managed layer stays a thin adapter over one read.

use std::ffi::c_void;
use std::ptr::null_mut;
use std::sync::{Mutex, OnceLock};
use std::time::{Duration, Instant};
use windows::core::{s, PCSTR, PCWSTR};
use windows::Win32::Foundation::HMODULE;
use windows::Win32::System::LibraryLoader::{
    GetProcAddress, LoadLibraryExW, LOAD_LIBRARY_SEARCH_SYSTEM32,
};

const NVML_OK: i32 = 0;
const GPU_CORE_SENSOR: u32 = 0;
const PROBE_COOLDOWN: Duration = Duration::from_secs(60);
const RATE_FAILURES_BEFORE_RECOVERY: u32 = 3;

#[repr(C)]
#[derive(Clone, Copy, Default)]
struct Utilization {
    gpu: u32,
    memory: u32,
}

type NvmlInit = unsafe extern "C" fn() -> i32;
type NvmlHandleByIndex = unsafe extern "C" fn(u32, *mut *mut c_void) -> i32;
type NvmlUtilizationRates = unsafe extern "C" fn(*mut c_void, *mut Utilization) -> i32;
type NvmlTemperature = unsafe extern "C" fn(*mut c_void, u32, *mut u32) -> i32;
type NvmlShutdown = unsafe extern "C" fn() -> i32;

#[derive(Default)]
struct Session {
    module: Option<HMODULE>,
    init: Option<NvmlInit>,
    handle_by_index: Option<NvmlHandleByIndex>,
    utilization_rates: Option<NvmlUtilizationRates>,
    temperature: Option<NvmlTemperature>,
    shutdown: Option<NvmlShutdown>,
    device: *mut c_void,
    ready: bool,
    last_probe: Option<Instant>,
    rate_failures: u32,
}

// A `nvmlDevice_t` is process-global and only ever used behind this mutex, so
// moving the cached pointer between threads is safe.
unsafe impl Send for Session {}

fn session() -> &'static Mutex<Session> {
    static SESSION: OnceLock<Mutex<Session>> = OnceLock::new();
    SESSION.get_or_init(|| Mutex::new(Session::default()))
}

fn lock() -> std::sync::MutexGuard<'static, Session> {
    session()
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner())
}

fn lookup<T>(module: HMODULE, name: PCSTR) -> Option<T> {
    let address = unsafe { GetProcAddress(module, name) };
    address?;
    // FARPROC carries the system ABI; NVML exports are cdecl with the same
    // single-pointer layout.
    Some(unsafe { std::mem::transmute_copy(&address) })
}

impl Session {
    /// A finished init must not be repeated, and a failed one is retried only
    /// once per minute. A clock that moved backwards counts as due, which keeps
    /// the read alive across sleep/resume instead of wedging it.
    fn probe_due(&self, now: Instant) -> bool {
        if self.ready {
            return false;
        }
        let Some(last) = self.last_probe else {
            return true;
        };
        now.checked_duration_since(last)
            .is_none_or(|elapsed| elapsed >= PROBE_COOLDOWN)
    }

    fn bind(&mut self) {
        if self.module.is_some() {
            return;
        }
        let name: Vec<u16> = "nvml.dll"
            .encode_utf16()
            .chain(std::iter::once(0))
            .collect();
        let Ok(module) =
            (unsafe { LoadLibraryExW(PCWSTR(name.as_ptr()), None, LOAD_LIBRARY_SEARCH_SYSTEM32) })
        else {
            // A failed load is not remembered: the next probe after the cooldown
            // tries again, which is what the managed DllImport retry also does.
            return;
        };
        self.module = Some(module);
        self.init = lookup(module, s!("nvmlInit_v2"));
        self.handle_by_index = lookup(module, s!("nvmlDeviceGetHandleByIndex_v2"));
        self.utilization_rates = lookup(module, s!("nvmlDeviceGetUtilizationRates"));
        self.temperature = lookup(module, s!("nvmlDeviceGetTemperature"));
        self.shutdown = lookup(module, s!("nvmlShutdown"));
    }

    fn end(&mut self) {
        if let Some(shutdown) = self.shutdown {
            unsafe {
                shutdown();
            }
        }
        self.device = null_mut();
        self.ready = false;
        self.rate_failures = 0;
    }

    fn ensure_ready(&mut self, now: Instant) -> bool {
        if self.ready {
            return true;
        }
        if !self.probe_due(now) {
            return false;
        }
        self.last_probe = Some(now);
        self.bind();
        let Some(init) = self.init else {
            return false;
        };
        let Some(handle_by_index) = self.handle_by_index else {
            return false;
        };
        let opened = unsafe { init() } == NVML_OK;
        let mut device = null_mut();
        if opened && unsafe { handle_by_index(0, &mut device) } == NVML_OK && !device.is_null() {
            self.device = device;
            self.ready = true;
            return true;
        }
        if opened {
            if let Some(shutdown) = self.shutdown {
                unsafe {
                    shutdown();
                }
            }
        }
        false
    }
}

/// GPU utilisation percentage, or `None` when NVML is absent, still cooling
/// down, or answers outside 0..=100. Never a fabricated zero.
pub fn read_utilization() -> Option<u32> {
    let now = Instant::now();
    let mut state = lock();
    if !state.ensure_ready(now) {
        return None;
    }
    let (Some(rates), device) = (state.utilization_rates, state.device) else {
        return None;
    };
    if device.is_null() {
        return None;
    }
    let mut value = Utilization::default();
    if unsafe { rates(device, &mut value) } == NVML_OK && value.gpu <= 100 {
        state.rate_failures = 0;
        return Some(value.gpu);
    }
    state.rate_failures += 1;
    if state.rate_failures >= RATE_FAILURES_BEFORE_RECOVERY {
        // Three refusals in a row mean the cached handle went stale (driver
        // reload, GPU power state). Drop it and let the next probe re-init
        // after the cooldown; until then the caller keeps its PDH reading.
        state.last_probe = Some(now);
        state.end();
    }
    None
}

/// GPU core temperature in Celsius, only where NVML answers and the value sits
/// in the physically plausible 6..=149 band.
pub fn read_temperature() -> Option<u32> {
    let now = Instant::now();
    let mut state = lock();
    if !state.ensure_ready(now) {
        return None;
    }
    let (Some(temperature), device) = (state.temperature, state.device) else {
        return None;
    };
    if device.is_null() {
        return None;
    }
    let mut celsius = 0u32;
    if unsafe { temperature(device, GPU_CORE_SENSOR, &mut celsius) } == NVML_OK
        && celsius > 5
        && celsius < 150
    {
        return Some(celsius);
    }
    None
}

/// Releases the optional provider so the driver can unload; the next read is
/// allowed to probe immediately again.
pub fn shutdown() {
    let mut state = lock();
    if state.ready {
        state.end();
    }
    state.last_probe = None;
}
