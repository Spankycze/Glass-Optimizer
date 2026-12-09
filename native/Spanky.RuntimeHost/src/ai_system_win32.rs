//! Win32 registr, validace původu (provenance) služeb/driverů a expanze cest pro `ai_system`.

use std::fs;
use std::io;
use std::path::{Component, Path, PathBuf};

use windows::core::PCWSTR;
use windows::Win32::Foundation::ERROR_SUCCESS;
use windows::Win32::System::Registry::{
    RegCloseKey, RegOpenKeyExW, RegQueryValueExW, RegSetValueExW, HKEY, HKEY_LOCAL_MACHINE,
    KEY_QUERY_VALUE, KEY_SET_VALUE, KEY_WOW64_64KEY, REG_DWORD, REG_SAM_FLAGS, REG_VALUE_TYPE,
};

use crate::ai_system_catalog::{CRITICAL_FRAGMENTS, CRITICAL_SERVICES};
use crate::ai_system_policy::normalize_system_image_path;
use crate::paths;

#[derive(Clone, Debug, Default)]
pub(crate) struct ServiceRegistryRow {
    pub(crate) name: String,
    pub(crate) image_path: Option<String>,
    pub(crate) service_type: Option<u32>,
    pub(crate) start: Option<i32>,
    pub(crate) service_dll: Option<String>,
    pub(crate) enum_count: Option<u32>,
}

pub(crate) fn wide(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

fn invalid(message: impl Into<String>) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, message.into())
}

struct RegistryKey(HKEY);

impl Drop for RegistryKey {
    fn drop(&mut self) {
        // SAFETY: Struktura vlastní pouze úspěšně otevřený klíč.
        let _ = unsafe { RegCloseKey(self.0) };
    }
}

fn open_registry(name: &str, writable: bool) -> io::Result<RegistryKey> {
    let subkey = format!(r"SYSTEM\CurrentControlSet\Services\{name}");
    let subkey = wide(&subkey);
    let mut handle = HKEY::default();
    let access = KEY_QUERY_VALUE
        | KEY_WOW64_64KEY
        | if writable {
            KEY_SET_VALUE
        } else {
            REG_SAM_FLAGS(0)
        };
    let status = unsafe {
        RegOpenKeyExW(
            HKEY_LOCAL_MACHINE,
            PCWSTR(subkey.as_ptr()),
            Some(0),
            access,
            &mut handle,
        )
    };
    if status != ERROR_SUCCESS {
        return Err(io::Error::from_raw_os_error(status.0 as i32));
    }
    Ok(RegistryKey(handle))
}

pub(crate) fn read_service_start(name: &str) -> io::Result<i32> {
    let key = open_registry(name, false)?;
    let value = wide("Start");
    let mut bytes = [0_u8; 4];
    let mut kind = REG_VALUE_TYPE::default();
    let mut size = bytes.len() as u32;
    let status = unsafe {
        RegQueryValueExW(
            key.0,
            PCWSTR(value.as_ptr()),
            None,
            Some(&mut kind),
            Some(bytes.as_mut_ptr()),
            Some(&mut size),
        )
    };
    if status != ERROR_SUCCESS || kind.0 != REG_DWORD.0 || size != 4 {
        return Err(invalid("služba nemá čitelný DWORD Start"));
    }
    Ok(i32::from_le_bytes(bytes))
}

pub(crate) fn write_service_start(name: &str, start: i32) -> io::Result<()> {
    let key = open_registry(name, true)?;
    let value = wide("Start");
    let bytes = start.to_le_bytes();
    let status =
        unsafe { RegSetValueExW(key.0, PCWSTR(value.as_ptr()), None, REG_DWORD, Some(&bytes)) };
    if status != ERROR_SUCCESS {
        return Err(io::Error::from_raw_os_error(status.0 as i32));
    }
    let readback = read_service_start(name)?;
    if readback != start {
        return Err(invalid("služba nepotvrdila požadovanou hodnotu Start"));
    }
    Ok(())
}

fn expand_environment(value: &str) -> String {
    let input = wide(value);
    let mut output = vec![0_u16; 32_768];
    let length = unsafe {
        windows::Win32::System::Environment::ExpandEnvironmentStringsW(
            PCWSTR(input.as_ptr()),
            Some(&mut output),
        )
    };
    if length == 0 || length as usize > output.len() {
        return value.to_string();
    }
    String::from_utf16(&output[..length as usize - 1]).unwrap_or_else(|_| value.to_string())
}

pub(crate) fn split_executable(value: &str) -> Option<(String, Option<String>)> {
    let value = expand_environment(value.trim());
    if value.is_empty() {
        return None;
    }
    if let Some(inner) = value.strip_prefix('"') {
        let close = inner.find('"')?;
        let executable = inner[..close].to_string();
        let rest = inner[close + 1..].trim();
        return Some((executable, (!rest.is_empty()).then(|| rest.to_string())));
    }
    if let Some((head, tail)) = value.split_once(char::is_whitespace) {
        let rest = tail.trim();
        // Standardní Windows svchost/služby v System32 jsou bez uvozovek s argumenty
        // (např. C:\WINDOWS\System32\svchost.exe -k ...). Nejednoznačné cesty s mezerou
        // v názvu adresáře (např. C:\Program Files\...) mají head bez přípony a dál fail-closed selžou.
        let lower_head = head.to_ascii_lowercase();
        if lower_head.ends_with(".exe") || lower_head.ends_with(".com") {
            return Some((
                head.to_string(),
                (!rest.is_empty()).then(|| rest.to_string()),
            ));
        }
        return None;
    }
    Some((value, None))
}

pub(crate) fn trusted_direct_file(
    raw: &str,
    directory: &Path,
    extensions: &[&str],
    allow_arguments: bool,
) -> Option<PathBuf> {
    let (executable, arguments) = split_executable(raw)?;
    if arguments.is_some() && !allow_arguments {
        return None;
    }
    let executable = normalize_system_image_path(&executable, &paths::windows_directory());
    if executable.len() < 3
        || !executable.as_bytes()[1].eq_ignore_ascii_case(&b':')
        || executable[2..].contains(':')
    {
        return None;
    }
    let path = Path::new(&executable);
    if path
        .components()
        .any(|component| matches!(component, Component::ParentDir | Component::CurDir))
    {
        return None;
    }
    let extension = path.extension()?.to_str()?.to_ascii_lowercase();
    if !extensions.iter().any(|allowed| extension == *allowed) {
        return None;
    }
    let canonical_file = fs::canonicalize(path).ok()?;
    let canonical_directory = fs::canonicalize(directory).ok()?;
    (canonical_file.parent()? == canonical_directory).then_some(canonical_file)
}

pub(crate) fn validate_service_provenance(row: &ServiceRegistryRow) -> Result<(), String> {
    let name = row.name.to_ascii_lowercase();
    if CRITICAL_SERVICES
        .iter()
        .any(|critical| name == critical.to_ascii_lowercase())
        || CRITICAL_FRAGMENTS
            .iter()
            .any(|fragment| name.contains(fragment))
    {
        return Err("kritická služba je chráněná denylistou".to_string());
    }
    if !matches!(row.service_type, Some(0x10 | 0x20)) {
        return Err("služba nemá podporovaný Win32 service type".to_string());
    }
    if !matches!(row.start, Some(2 | 3)) {
        return Err("služba není v Automatic/Demand stavu".to_string());
    }
    let system32 = paths::system32_directory();
    let image = row
        .image_path
        .as_deref()
        .ok_or_else(|| "služba nemá ImagePath".to_string())?;
    let executable = trusted_direct_file(image, &system32, &["exe", "com"], true)
        .ok_or_else(|| "ImagePath není přímo v System32".to_string())?;
    let stem = executable
        .file_stem()
        .and_then(|stem| stem.to_str())
        .unwrap_or_default()
        .to_ascii_lowercase();
    if matches!(stem.as_str(), "rundll32" | "dllhost") {
        return Err("nepodporovaný image host".to_string());
    }
    if stem == "svchost" {
        let dll = row
            .service_dll
            .as_deref()
            .ok_or_else(|| "svchost služba nemá ServiceDll".to_string())?;
        trusted_direct_file(dll, &system32, &["dll"], false)
            .ok_or_else(|| "ServiceDll není přímo v System32".to_string())?;
    } else if let Some(dll) = row.service_dll.as_deref() {
        trusted_direct_file(dll, &system32, &["dll"], false)
            .ok_or_else(|| "ServiceDll není přímo v System32".to_string())?;
    }
    Ok(())
}

pub(crate) fn validate_driver_provenance(row: &ServiceRegistryRow) -> Result<(), String> {
    if row.service_type != Some(1) {
        return Err("driver nemá kernel driver type".to_string());
    }
    if !matches!(row.start, Some(2..=4)) {
        return Err("driver má nepodporovaný Start".to_string());
    }
    if row.service_dll.is_some() {
        return Err("driver má nečekanou ServiceDll".to_string());
    }
    let image = row
        .image_path
        .as_deref()
        .ok_or_else(|| "driver nemá ImagePath".to_string())?;
    trusted_direct_file(
        image,
        &paths::system32_directory().join("drivers"),
        &["sys"],
        false,
    )
    .ok_or_else(|| "driver ImagePath není přímo v System32\\drivers".to_string())?;
    Ok(())
}
