use std::path::{Path, PathBuf};

use windows::core::GUID;
use windows::core::PCWSTR;
use windows::Win32::Foundation::ERROR_SUCCESS;
use windows::Win32::System::Com::CoTaskMemFree;
use windows::Win32::System::Environment::ExpandEnvironmentStringsW;
use windows::Win32::System::Registry::{
    RegCloseKey, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_LOCAL_MACHINE, KEY_READ,
    KEY_WOW64_32KEY, KEY_WOW64_64KEY, REG_EXPAND_SZ, REG_SZ, REG_VALUE_TYPE,
};
use windows::Win32::System::SystemInformation::{GetSystemDirectoryW, GetWindowsDirectoryW};
use windows::Win32::UI::Shell::{
    FOLDERID_LocalAppData, FOLDERID_ProgramData, FOLDERID_ProgramFiles, FOLDERID_ProgramFilesX86,
    SHGetKnownFolderPath, KF_FLAG_DEFAULT,
};

/// Verzi poskytuje `build.rs`: `SPANKY_VERSION` z build skriptu, jinak `Cargo.toml`.
pub fn version() -> &'static str {
    env!("SPANKY_HOST_VERSION")
}

pub fn local_app_data_root() -> PathBuf {
    known_folder(&FOLDERID_LocalAppData)
        .or_else(|| std::env::var_os("LOCALAPPDATA").map(PathBuf::from))
        .unwrap_or_else(|| PathBuf::from(r"C:\Users\Default\AppData\Local"))
        .join("SpankyhoOptimizer")
}

pub fn program_data_root() -> PathBuf {
    known_folder(&FOLDERID_ProgramData)
        .or_else(|| std::env::var_os("ProgramData").map(PathBuf::from))
        .unwrap_or_else(|| PathBuf::from(r"C:\ProgramData"))
        .join("SpankyhoOptimizer")
}

/// The bare `Program Files` directory, before any product folder is appended.
pub fn program_files_base() -> PathBuf {
    known_folder(&FOLDERID_ProgramFiles)
        .or_else(|| std::env::var_os("ProgramW6432").map(PathBuf::from))
        .or_else(|| std::env::var_os("ProgramFiles").map(PathBuf::from))
        .unwrap_or_else(|| PathBuf::from(r"C:\Program Files"))
}

pub fn program_files_root() -> PathBuf {
    program_files_base().join("SpankyhoOptimizer")
}

/// The bare 32-bit `Program Files` directory.
pub fn program_files_x86_base() -> PathBuf {
    known_folder(&FOLDERID_ProgramFilesX86)
        .or_else(|| std::env::var_os("ProgramFiles(x86)").map(PathBuf::from))
        .unwrap_or_else(|| PathBuf::from(r"C:\Program Files (x86)"))
}

pub fn program_files_x86_root() -> PathBuf {
    program_files_x86_base().join("SpankyhoOptimizer")
}

pub fn windows_directory() -> PathBuf {
    directory(GetWindowsDirectoryW).unwrap_or_else(|| PathBuf::from(r"C:\Windows"))
}

pub fn system32_directory() -> PathBuf {
    directory(GetSystemDirectoryW).unwrap_or_else(|| windows_directory().join("System32"))
}

pub fn fan_agent_root() -> PathBuf {
    local_app_data_root().join("FanAgent")
}

pub fn fan_agent_file(name: &str) -> PathBuf {
    fan_agent_root().join(name)
}

pub fn fan_profile_path() -> PathBuf {
    local_app_data_root().join("fan-profile.json")
}

pub fn ai_smart_model_path() -> PathBuf {
    fan_agent_file("ai-smart-model.json")
}

pub fn adaptive_power_runtime_path() -> PathBuf {
    fan_agent_file("adaptive-power-runtime.json")
}

pub fn runtime_host_root() -> PathBuf {
    local_app_data_root().join("RuntimeHost")
}

pub fn staged_runtime_host(version: &str) -> PathBuf {
    runtime_host_root()
        .join(version)
        .join("SpankyhoOptimizer.RuntimeHost.exe")
}

pub fn executable_directory() -> PathBuf {
    std::env::current_exe()
        .ok()
        .and_then(|path| path.parent().map(Path::to_path_buf))
        .unwrap_or_else(|| PathBuf::from("."))
}

pub fn runtime_host_path() -> PathBuf {
    let staged = staged_runtime_host(version());
    if staged.is_file() {
        return staged;
    }
    let candidate = executable_directory().join("SpankyhoOptimizer.RuntimeHost.exe");
    if candidate.is_file() {
        return candidate;
    }
    let current = std::env::current_exe().unwrap_or_default();
    if is_runtime_host_file(&current) {
        current
    } else {
        PathBuf::new()
    }
}

pub fn main_executable_path() -> PathBuf {
    let candidate = executable_directory().join("SpankyhoOptimizer.exe");
    if candidate.is_file() {
        return candidate;
    }
    let current = std::env::current_exe().unwrap_or_default();
    if current
        .file_stem()
        .and_then(|stem| stem.to_str())
        .is_some_and(|stem| stem.eq_ignore_ascii_case("SpankyhoOptimizer"))
    {
        return current;
    }
    installed_main_executable_path().unwrap_or_default()
}

pub fn hardware_bridge_root() -> PathBuf {
    // The managed HardwareTelemetryBridgeService reads the snapshot, stamp and
    // task XML from "SpankyhoOptimizer" WITHOUT the space (a literal in its
    // BridgeRoot), while the trusted host executable lives in
    // "Spankyho Optimizer". Write where the managed side looks.
    known_folder(&FOLDERID_ProgramFiles)
        .or_else(|| std::env::var_os("ProgramW6432").map(PathBuf::from))
        .or_else(|| std::env::var_os("ProgramFiles").map(PathBuf::from))
        .unwrap_or_else(|| PathBuf::from(r"C:\Program Files"))
        .join("SpankyhoOptimizer")
        .join("HardwareBridge")
}

pub fn hardware_bridge_snapshot_path() -> PathBuf {
    hardware_bridge_root().join("hardware-telemetry-bridge.json")
}

pub fn hardware_bridge_registration_path() -> PathBuf {
    hardware_bridge_root().join("current.registration")
}

pub fn hardware_bridge_task_xml_path() -> PathBuf {
    hardware_bridge_root().join("hardware-telemetry-bridge-task.xml")
}

pub fn module_log(module: &str) -> PathBuf {
    let safe: String = module
        .chars()
        .map(|c| {
            if c.is_ascii_alphanumeric() || c == '-' || c == '_' {
                c
            } else {
                '_'
            }
        })
        .collect();
    program_data_root().join(format!("{}.log", safe.to_ascii_lowercase()))
}

pub fn is_runtime_host_file(path: &Path) -> bool {
    path.file_stem()
        .and_then(|stem| stem.to_str())
        .is_some_and(|stem| stem.eq_ignore_ascii_case("SpankyhoOptimizer.RuntimeHost"))
}

fn installed_main_executable_path() -> Option<PathBuf> {
    const SUBKEY: &str = r"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\SpankyhoOptimizer";
    let subkey: Vec<u16> = SUBKEY.encode_utf16().chain(std::iter::once(0)).collect();
    let value_name: Vec<u16> = "InstallLocation"
        .encode_utf16()
        .chain(std::iter::once(0))
        .collect();
    for view in [KEY_WOW64_64KEY, KEY_WOW64_32KEY] {
        let mut handle = HKEY::default();
        // SAFETY: Oba řetězce jsou null-terminated a handle je platný výstup.
        let status = unsafe {
            RegOpenKeyExW(
                HKEY_LOCAL_MACHINE,
                PCWSTR(subkey.as_ptr()),
                Some(0),
                KEY_READ | view,
                &mut handle,
            )
        };
        if status != ERROR_SUCCESS {
            continue;
        }
        let key = RegistryKey(handle);
        let mut kind = REG_VALUE_TYPE::default();
        let mut bytes = [0_u8; 32_768];
        let mut size = bytes.len() as u32;
        // SAFETY: Buffer a velikost odpovídají RegQueryValueExW kontraktu.
        let status = unsafe {
            RegQueryValueExW(
                key.0,
                PCWSTR(value_name.as_ptr()),
                None,
                Some(&mut kind),
                Some(bytes.as_mut_ptr()),
                Some(&mut size),
            )
        };
        if status != ERROR_SUCCESS
            || (kind.0 != REG_SZ.0 && kind.0 != REG_EXPAND_SZ.0)
            || size as usize > bytes.len()
            || !(size as usize).is_multiple_of(2)
        {
            continue;
        }
        let units: Vec<u16> = bytes[..size as usize]
            .as_chunks::<2>()
            .0
            .iter()
            .map(|pair| u16::from_le_bytes([pair[0], pair[1]]))
            .collect();
        let end = units
            .iter()
            .position(|unit| *unit == 0)
            .unwrap_or(units.len());
        let Some(location) = String::from_utf16(&units[..end]).ok() else {
            continue;
        };
        let location = expand_environment(&location);
        let location = location.trim().trim_matches('"').trim();
        if location.is_empty() {
            continue;
        }
        let candidate = Path::new(location).join("SpankyhoOptimizer.exe");
        if candidate.is_file() {
            return Some(candidate);
        }
    }
    None
}

fn expand_environment(value: &str) -> String {
    let input: Vec<u16> = value.encode_utf16().chain(std::iter::once(0)).collect();
    let mut output = vec![0_u16; 32_768];
    // SAFETY: Vstup i výstup jsou null-terminated UTF-16 buffery s deklarovanou kapacitou.
    let length = unsafe { ExpandEnvironmentStringsW(PCWSTR(input.as_ptr()), Some(&mut output)) };
    if length == 0 || length as usize > output.len() {
        return value.to_string();
    }
    String::from_utf16(&output[..length as usize - 1]).unwrap_or_else(|_| value.to_string())
}

struct RegistryKey(HKEY);

impl Drop for RegistryKey {
    fn drop(&mut self) {
        // SAFETY: Struktura vlastní pouze úspěšně otevřený registrový klíč.
        let _ = unsafe { RegCloseKey(self.0) };
    }
}

fn known_folder(id: &GUID) -> Option<PathBuf> {
    // SAFETY: Výstupní ukazatel směřuje na platnou místní proměnnou; při úspěchu
    // je vrácená CoTaskMem alokace uvolněna po zkopírování cesty.
    let path = unsafe { SHGetKnownFolderPath(id, KF_FLAG_DEFAULT, None) }.ok()?;
    // SAFETY: SHGetKnownFolderPath vrací null-terminated UTF-16 alokovaný CoTaskMem.
    let value = unsafe { path.to_string() }.ok();
    // SAFETY: Stejná alokace byla právě zkopírována do Rust String.
    unsafe { CoTaskMemFree(Some(path.as_ptr().cast())) };
    value.filter(|value| !value.is_empty()).map(PathBuf::from)
}

fn directory(api: unsafe fn(Option<&mut [u16]>) -> u32) -> Option<PathBuf> {
    let mut buffer = [0_u16; 32768];
    // SAFETY: Buffer i jeho délka odpovídají WinAPI kontraktu.
    let length = unsafe { api(Some(&mut buffer)) };
    if length == 0 || length as usize >= buffer.len() {
        return None;
    }
    String::from_utf16(&buffer[..length as usize])
        .ok()
        .filter(|value| !value.is_empty())
        .map(PathBuf::from)
}
