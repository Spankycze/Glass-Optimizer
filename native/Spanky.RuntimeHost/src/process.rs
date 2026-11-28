use std::io;
use std::os::windows::ffi::OsStringExt;
use std::path::PathBuf;
use windows::core::PWSTR;
use windows::Win32::Foundation::{CloseHandle, HANDLE, HLOCAL};
use windows::Win32::Security::Authorization::ConvertSidToStringSidW;
use windows::Win32::Security::{
    GetTokenInformation, TokenElevation, TokenUser, TOKEN_ELEVATION, TOKEN_QUERY, TOKEN_USER,
};
use windows::Win32::System::RemoteDesktop::ProcessIdToSessionId;
use windows::Win32::System::Threading::{
    GetCurrentProcess, GetCurrentProcessId, GetProcessTimes, OpenProcess, OpenProcessToken,
    QueryFullProcessImageNameW, SetPriorityClass, BELOW_NORMAL_PRIORITY_CLASS, PROCESS_NAME_WIN32,
    PROCESS_QUERY_LIMITED_INFORMATION,
};

#[derive(Clone, Debug, Eq, PartialEq)]
pub struct ProcessIdentity {
    pub process_id: u32,
    pub name: String,
    pub executable_path: PathBuf,
    pub started_utc: i64,
}

pub fn current_process_id() -> u32 {
    // SAFETY: GetCurrentProcessId nemá argumenty ani vlastněný prostředek.
    unsafe { GetCurrentProcessId() }
}

pub fn current_session_id() -> io::Result<u32> {
    let mut session = 0_u32;
    // SAFETY: Výstupní ukazatel směřuje na platnou místní proměnnou.
    unsafe { ProcessIdToSessionId(current_process_id(), &mut session) }
        .map_err(|error| io::Error::from_raw_os_error(error.code().0))?;
    Ok(session)
}

pub fn current_process_identity() -> io::Result<ProcessIdentity> {
    process_identity_from_handle(current_process_id(), current_process_handle())
}

pub fn try_process_identity(process_id: u32) -> io::Result<Option<ProcessIdentity>> {
    if process_id == 0 {
        return Ok(None);
    }
    // SAFETY: Požadované právo je read-only; handle je uzavřen vlastníkem.
    let handle = match unsafe { OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, process_id) }
    {
        Ok(handle) => OwnedHandle(handle),
        Err(error) if error.code().0 == 87 => return Ok(None),
        Err(error) => return Err(io::Error::from_raw_os_error(error.code().0)),
    };
    let creation = process_creation_time(handle.0)?;
    let executable_path = process_executable_path(handle.0)?;
    let name = executable_path
        .file_stem()
        .and_then(|name| name.to_str())
        .unwrap_or_default()
        .to_owned();
    Ok(Some(ProcessIdentity {
        process_id,
        name,
        executable_path,
        started_utc: filetime_to_ticks(creation),
    }))
}

pub fn process_matches_heartbeat(process_id: u32, heartbeat_utc: i64) -> io::Result<bool> {
    let Some(process) = try_process_identity(process_id)? else {
        return Ok(false);
    };
    if !process
        .name
        .eq_ignore_ascii_case("SpankyhoOptimizer.RuntimeHost")
        && !process.name.eq_ignore_ascii_case("SpankyhoOptimizer")
    {
        return Ok(false);
    }
    Ok(process.started_utc <= heartbeat_utc.saturating_add(20_000_000))
}

pub fn is_local_system() -> io::Result<bool> {
    Ok(current_user_sid()? == "S-1-5-18")
}

pub fn current_user_sid() -> io::Result<String> {
    // Error::code() vrací plný HRESULT (FACILITY_WIN32 | kód), ne holý Win32
    // kód: ERROR_INSUFFICIENT_BUFFER je 0x8007007A, ne 122. Porovnání s 122
    // nikdy neuspělo a úmyslný size-probe fail padal jako skutečná chyba
    // (28. 11.: fan agent task registration failed).
    const HRESULT_ERROR_INSUFFICIENT_BUFFER: i32 = 0x8007_007Au32 as i32;
    let token = process_token(current_process_handle())?;
    let mut required = 0_u32;
    // SAFETY: Token patří aktuálnímu procesu; null buffer pouze zjišťuje velikost.
    let status = unsafe { GetTokenInformation(token.0, TokenUser, None, 0, &mut required) };
    let insufficient_buffer = status.as_ref().err().map(|error| error.code().0)
        == Some(HRESULT_ERROR_INSUFFICIENT_BUFFER);
    if !status.is_ok() && !insufficient_buffer {
        return Err(io::Error::from_raw_os_error(
            status.err().map_or(1, |error| error.code().0),
        ));
    }
    if required == 0 {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "empty process token identity",
        ));
    }
    let mut buffer = vec![0_usize; (required as usize).div_ceil(size_of::<usize>())];
    // SAFETY: Buffer má požadovanou velikost a dostatečné zarovnání pro TOKEN_USER.
    unsafe {
        GetTokenInformation(
            token.0,
            TokenUser,
            Some(buffer.as_mut_ptr().cast()),
            required,
            &mut required,
        )
    }
    .map_err(|error| io::Error::from_raw_os_error(error.code().0))?;
    // SAFETY: GetTokenInformation naplnil platný TOKEN_USER v bufferu.
    let identity = unsafe { &*buffer.as_ptr().cast::<TOKEN_USER>() };
    if identity.User.Sid.0.is_null() {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "empty process token SID",
        ));
    }
    let mut text = windows::core::PWSTR::null();
    // SAFETY: SID pochází z platného tokenu a text je writable lokální proměnná.
    unsafe { ConvertSidToStringSidW(identity.User.Sid, &mut text) }
        .map_err(|error| io::Error::from_raw_os_error(error.code().0))?;
    // SAFETY: Při úspěchu ConvertSidToStringSidW vrátil alokaci LocalFree.
    let sid = unsafe { text.to_string() }.unwrap_or_default();
    unsafe { windows::Win32::Foundation::LocalFree(Some(HLOCAL(text.0.cast()))) };
    Ok(sid)
}

pub fn is_elevated() -> io::Result<bool> {
    let token = process_token(current_process_handle())?;
    let mut elevation = TOKEN_ELEVATION::default();
    let mut returned = 0_u32;
    // SAFETY: Token patří aktuálnímu procesu; výstupní struktura a velikost jsou platné.
    unsafe {
        GetTokenInformation(
            token.0,
            TokenElevation,
            Some((&mut elevation as *mut TOKEN_ELEVATION).cast()),
            size_of::<TOKEN_ELEVATION>() as u32,
            &mut returned,
        )
    }
    .map_err(|error| io::Error::from_raw_os_error(error.code().0))?;
    Ok(elevation.TokenIsElevated != 0)
}

pub fn configure_low_overhead_process() {
    // SAFETY: GetCurrentProcess vrací pseudo-hANDLE, který se neuzavírá.
    let process = unsafe { GetCurrentProcess() };
    // SAFETY: Pseudo-hANDLE patří aktuálnímu procesu a platí po celé volání.
    let _ = unsafe { SetPriorityClass(process, BELOW_NORMAL_PRIORITY_CLASS) };
}

pub fn current_process_handle() -> HANDLE {
    // SAFETY: GetCurrentProcess vrací pseudo-hANDLE, který se neuzavírá.
    unsafe { GetCurrentProcess() }
}

fn process_token(process: HANDLE) -> io::Result<OwnedHandle> {
    let mut token = HANDLE::default();
    // SAFETY: Handle patří aktuálnímu procesu a token je writable lokální proměnná.
    unsafe { OpenProcessToken(process, TOKEN_QUERY, &mut token) }
        .map_err(|error| io::Error::from_raw_os_error(error.code().0))?;
    Ok(OwnedHandle(token))
}

fn process_creation_time(process: HANDLE) -> io::Result<windows::Win32::Foundation::FILETIME> {
    let mut creation = windows::Win32::Foundation::FILETIME::default();
    let mut exit = windows::Win32::Foundation::FILETIME::default();
    let mut kernel = windows::Win32::Foundation::FILETIME::default();
    let mut user = windows::Win32::Foundation::FILETIME::default();
    // SAFETY: Handle má PROCESS_QUERY_LIMITED_INFORMATION a všechny výstupy jsou platné.
    unsafe { GetProcessTimes(process, &mut creation, &mut exit, &mut kernel, &mut user) }
        .map_err(|error| io::Error::from_raw_os_error(error.code().0))?;
    Ok(creation)
}

fn process_executable_path(process: HANDLE) -> io::Result<PathBuf> {
    let mut buffer = vec![0_u16; 32768];
    let mut length = buffer.len() as u32;
    // SAFETY: Buffer a jeho délka odpovídají kontraktu; handle je read-only query handle.
    unsafe {
        QueryFullProcessImageNameW(
            process,
            PROCESS_NAME_WIN32,
            PWSTR(buffer.as_mut_ptr()),
            &mut length,
        )
    }
    .map_err(|error| io::Error::from_raw_os_error(error.code().0))?;
    if length as usize > buffer.len() {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "process executable path exceeds the fixed limit",
        ));
    }
    Ok(PathBuf::from(std::ffi::OsString::from_wide(
        &buffer[..length as usize],
    )))
}

fn process_identity_from_handle(process_id: u32, process: HANDLE) -> io::Result<ProcessIdentity> {
    let creation = process_creation_time(process)?;
    let executable_path = process_executable_path(process)?;
    let name = executable_path
        .file_stem()
        .and_then(|name| name.to_str())
        .unwrap_or_default()
        .to_owned();
    Ok(ProcessIdentity {
        process_id,
        name,
        executable_path,
        started_utc: filetime_to_ticks(creation),
    })
}

fn filetime_to_ticks(value: windows::Win32::Foundation::FILETIME) -> i64 {
    (((value.dwHighDateTime as u64) << 32) | u64::from(value.dwLowDateTime)) as i64
}

struct OwnedHandle(HANDLE);

impl Drop for OwnedHandle {
    fn drop(&mut self) {
        if !self.0.is_invalid() {
            // SAFETY: Tato instance vlastní platný WinAPI handle a drop nastane jednou.
            let _ = unsafe { CloseHandle(self.0) };
        }
    }
}
