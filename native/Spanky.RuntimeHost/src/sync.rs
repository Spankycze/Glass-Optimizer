use std::fs::{self, File};
use std::io;
use std::marker::PhantomData;
use std::os::windows::ffi::OsStrExt;
use std::os::windows::io::FromRawHandle;
use std::path::{Path, PathBuf};
use std::rc::Rc;
use std::time::{Duration, Instant};

use crate::cancel::CancellationToken;

use windows::core::PCWSTR;
use windows::Win32::Foundation::{
    CloseHandle, GetLastError, LocalFree, ERROR_ACCESS_DENIED, ERROR_LOCK_VIOLATION,
    ERROR_SHARING_VIOLATION, GENERIC_READ, GENERIC_WRITE, HANDLE, HLOCAL, WAIT_ABANDONED_0,
    WAIT_FAILED, WAIT_OBJECT_0, WAIT_TIMEOUT,
};
use windows::Win32::Security::Authorization::ConvertStringSecurityDescriptorToSecurityDescriptorW;
use windows::Win32::Security::{PSECURITY_DESCRIPTOR, SECURITY_ATTRIBUTES};
use windows::Win32::Storage::FileSystem::{
    CreateFileW, FILE_ATTRIBUTE_NORMAL, FILE_FLAGS_AND_ATTRIBUTES, FILE_SHARE_NONE, OPEN_ALWAYS,
    SYNCHRONIZE,
};
use windows::Win32::System::Threading::{
    CreateMutexW, OpenMutexW, ReleaseMutex, WaitForSingleObject, SYNCHRONIZATION_ACCESS_RIGHTS,
};

/// Kódy, kdy je zámka jen dočasně obsazená: soupeř ji drží nebo v ní probíhá
/// zápis. Jiná odmítnutí (oprávnění, cesta) opakovaným čekáním nezmizí.
const FILE_BUSY_CODES: [u32; 2] = [ERROR_SHARING_VIOLATION.0, ERROR_LOCK_VIOLATION.0];

/// Selhání čekání se nepozná z návratové hodnoty: `WaitForSingleObject`
/// vrátí jen `WAIT_FAILED` a pravý důvod leží v `GetLastError()`. Bez
/// přečtení by deník hlásil „(os error -1)“ místo skutečné příčiny.
/// Volá se před `CloseHandle`, protože i uzavírání může přepsat poslední chybu.
fn wait_failure() -> io::Error {
    // SAFETY: Čte se bezprostředně po volání, které vrátilo WAIT_FAILED.
    let code = unsafe { GetLastError() }.0;
    if code != 0 {
        return io::Error::from_raw_os_error(code as i32);
    }
    // `WAIT_FAILED` je návratová hodnota čekání (0xFFFFFFFF), ne Win32 chybové
    // číslo. Vetočit ji jako `from_raw_os_error` dalo text „(os error -1)“, který
    // nemá příčinu ani význam. Když API nezanechalo žádný důvod, deník musí
    // nést aspoň fakt, že selhalo čekání, a hodnotu `GetLastError()`.
    io::Error::other(format!(
        "WAIT_FAILED (return 0x{:08X}, GetLastError = {code})",
        WAIT_FAILED.0
    ))
}

pub struct PathFileGuard {
    _file: File,
}

pub fn acquire_path_file_lock(
    ownership_path: &Path,
    cancellation: &CancellationToken,
) -> io::Result<Option<PathFileGuard>> {
    let mut lock_path = ownership_path.as_os_str().to_owned();
    lock_path.push(".lock");
    let lock_path = PathBuf::from(lock_path);
    if let Some(parent) = lock_path.parent() {
        fs::create_dir_all(parent)?;
    }
    let deadline = Instant::now() + Duration::from_secs(60);
    loop {
        if cancellation.is_cancelled() {
            return Ok(None);
        }
        let wide = lock_path
            .as_os_str()
            .encode_wide()
            .chain(Some(0))
            .collect::<Vec<_>>();
        let opened = unsafe {
            CreateFileW(
                PCWSTR(wide.as_ptr()),
                (GENERIC_READ | GENERIC_WRITE).0,
                FILE_SHARE_NONE,
                None,
                OPEN_ALWAYS,
                FILE_FLAGS_AND_ATTRIBUTES(FILE_ATTRIBUTE_NORMAL.0),
                None,
            )
        };
        match opened {
            Ok(handle) => {
                // SAFETY: CreateFileW vrátil jedinečný vlastněný handle; File jej zavře právě jednou.
                let file = unsafe { File::from_raw_handle(handle.0) };
                return Ok(Some(PathFileGuard { _file: file }));
            }
            // `windows` oznamuje odmítnutí sdílení jako `0x80070020`/`0x80070021`,
            // tedy syrové číslo se musí nejdřív rozbalit; jinak by 60sekundové
            // čekání na uvolněnou zámku zůstalo mrtvé a majetkový deník by padl.
            Err(error)
                if FILE_BUSY_CODES
                    .contains(&(crate::win32_error::win32_code(error.code().0) as u32)) =>
            {
                let remaining = deadline.saturating_duration_since(Instant::now());
                if remaining.is_zero() {
                    return Err(io::Error::new(
                        io::ErrorKind::TimedOut,
                        "Souborový zámek nebyl získán do 60 sekund",
                    ));
                }
                if cancellation.wait_or_timeout(remaining.min(Duration::from_millis(50)))
                    == crate::cancel::WaitOutcome::Cancelled
                {
                    return Ok(None);
                }
            }
            Err(error) => return Err(crate::win32_error::io_error(error)),
        }
    }
}

/// `CreateMutexW` žádá `MUTEX_ALL_ACCESS`. Objekt, jehož vlastník zakázal
/// modifikační práva, proto vrátil `ERROR_ACCESS_DENIED` (`0x80070005`), ačkoli
/// na čekání stačí `SYNCHRONIZE`. Fallback otevírá existující mutex jen s
/// právem k čekání; chybějící objekt (`ERROR_FILE_NOT_FOUND`) zůstává chyba.
fn create_or_open_mutex(
    name: &str,
    attributes: Option<&SECURITY_ATTRIBUTES>,
) -> io::Result<HANDLE> {
    let wide: Vec<u16> = name.encode_utf16().chain(std::iter::once(0)).collect();
    let attributes = attributes.map(|attributes| attributes as *const SECURITY_ATTRIBUTES);
    // SAFETY: Název je null-terminated UTF-16; atributy buď nejsou, nebo platí do návratu.
    match unsafe { CreateMutexW(attributes, false, PCWSTR(wide.as_ptr())) } {
        Ok(handle) => Ok(handle),
        // `windows` oznamuje odmítnutí jako `0x80070005`, tedy syrové číslo se
        // musí nejdřív rozbalit.
        Err(error)
            if crate::win32_error::win32_code(error.code().0) as u32 == ERROR_ACCESS_DENIED.0 =>
        {
            // SAFETY: Název je platný UTF-16; otevíráme pouze existující mutex.
            unsafe {
                OpenMutexW(
                    SYNCHRONIZATION_ACCESS_RIGHTS(SYNCHRONIZE.0),
                    false,
                    PCWSTR(wide.as_ptr()),
                )
            }
            .map_err(crate::win32_error::io_error)
        }
        Err(error) => Err(crate::win32_error::io_error(error)),
    }
}

pub fn acquire_named_mutex(name: &str, timeout_ms: u32) -> io::Result<Option<NamedMutexGuard>> {
    let handle = create_or_open_mutex(name, None)?;
    // SAFETY: Handle pochází z CreateMutexW/OpenMutexW a zůstává platný až do zavření.
    let wait = unsafe { WaitForSingleObject(handle, timeout_ms) };
    match wait {
        WAIT_OBJECT_0 | WAIT_ABANDONED_0 => Ok(Some(NamedMutexGuard {
            handle: Some(handle),
            _thread_affine: PhantomData,
        })),
        WAIT_TIMEOUT => {
            // SAFETY: Mutex nebyl získán, ale handle je stále vlastněn tímto kódem.
            unsafe { CloseHandle(handle) }
                .map_err(crate::win32_error::io_error)?;
            Ok(None)
        }
        _ => {
            let cause = wait_failure();
            // SAFETY: Čekání selhalo; handle musí být uzavřen.
            let _ = unsafe { CloseHandle(handle) };
            Err(cause)
        }
    }
}

pub fn acquire_named_mutex_cancellable(
    name: &str,
    timeout_ms: u32,
    cancellation: &CancellationToken,
) -> io::Result<Option<NamedMutexGuard>> {
    let handle = create_or_open_mutex(name, None)?;
    let deadline = Instant::now() + Duration::from_millis(u64::from(timeout_ms));
    loop {
        if cancellation.is_cancelled() {
            // SAFETY: Handle byl vytvořen tímto vláknem a dosud není uzavřen.
            let _ = unsafe { CloseHandle(handle) };
            return Ok(None);
        }
        let remaining = deadline.saturating_duration_since(Instant::now());
        if remaining.is_zero() {
            // SAFETY: Handle byl vytvořen tímto vláknem a dosud není uzavřen.
            let _ = unsafe { CloseHandle(handle) };
            return Ok(None);
        }
        // SAFETY: Krátké čekání umožňuje kontrolovat cancellation bez opuštění vlákna.
        let wait = unsafe { WaitForSingleObject(handle, remaining.as_millis().min(25) as u32) };
        match wait {
            WAIT_OBJECT_0 | WAIT_ABANDONED_0 => {
                return Ok(Some(NamedMutexGuard {
                    handle: Some(handle),
                    _thread_affine: PhantomData,
                }));
            }
            WAIT_TIMEOUT => {}
            _ => {
                let cause = wait_failure();
                // SAFETY: Čekání selhalo; handle musí být uzavřen.
                let _ = unsafe { CloseHandle(handle) };
                return Err(cause);
            }
        }
    }
}

pub fn acquire_named_mutex_world(
    name: &str,
    timeout_ms: u32,
) -> io::Result<Option<NamedMutexGuard>> {
    let handle = create_world_mutex(name)?;
    // SAFETY: Handle pochází z CreateMutexW/OpenMutexW a zůstává platný až do zavření.
    let wait = unsafe { WaitForSingleObject(handle, timeout_ms) };
    match wait {
        WAIT_OBJECT_0 | WAIT_ABANDONED_0 => Ok(Some(NamedMutexGuard {
            handle: Some(handle),
            _thread_affine: PhantomData,
        })),
        WAIT_TIMEOUT => {
            // SAFETY: Mutex nebyl získán, ale handle je stále vlastněn tímto kódem.
            unsafe { CloseHandle(handle) }
                .map_err(crate::win32_error::io_error)?;
            Ok(None)
        }
        _ => {
            let cause = wait_failure();
            // SAFETY: Čekání selhalo; handle musí být uzavřen.
            let _ = unsafe { CloseHandle(handle) };
            Err(cause)
        }
    }
}

fn create_world_mutex(name: &str) -> io::Result<HANDLE> {
    let sddl: Vec<u16> = "D:(A;;GA;;;WD)"
        .encode_utf16()
        .chain(std::iter::once(0))
        .collect();
    let mut descriptor = PSECURITY_DESCRIPTOR::default();
    // SAFETY: SDDL i výstupní ukazatel jsou platné po celé dobu konverze.
    unsafe {
        ConvertStringSecurityDescriptorToSecurityDescriptorW(
            PCWSTR(sddl.as_ptr()),
            1,
            &mut descriptor,
            None,
        )
    }
    .map_err(crate::win32_error::io_error)?;
    let descriptor = OwnedSecurityDescriptor(descriptor);
    let attributes = SECURITY_ATTRIBUTES {
        nLength: std::mem::size_of::<SECURITY_ATTRIBUTES>() as u32,
        lpSecurityDescriptor: descriptor.0 .0,
        bInheritHandle: false.into(),
    };
    // Fallback na `SYNCHRONIZE` je součást `create_or_open_mutex`: cizí vlastník,
    // který upře modifikační práva, nám čekání na mutex stejně dovolí a
    // `MUTEX_ALL_ACCESS` by selhal i kdyby ochrana běžela.
    create_or_open_mutex(name, Some(&attributes))
}

struct OwnedSecurityDescriptor(PSECURITY_DESCRIPTOR);

impl Drop for OwnedSecurityDescriptor {
    fn drop(&mut self) {
        // SAFETY: Deskriptor byl alokován ConvertStringSecurityDescriptorToSecurityDescriptorW.
        let _ = unsafe { LocalFree(Some(HLOCAL(self.0 .0))) };
    }
}

pub struct NamedMutexGuard {
    handle: Option<HANDLE>,
    _thread_affine: PhantomData<Rc<()>>,
}

impl NamedMutexGuard {
    pub fn release(mut self) -> io::Result<()> {
        self.release_handle()
    }

    fn release_handle(&mut self) -> io::Result<()> {
        let Some(handle) = self.handle.take() else {
            return Ok(());
        };
        // SAFETY: Guard drží získaný mutex a je připoutaný k získávajícímu vláknu.
        let released = unsafe { ReleaseMutex(handle) };
        // SAFETY: Po uvolnění mutexu není potřeba držet jeho handle.
        let _ = unsafe { CloseHandle(handle) };
        released.map_err(crate::win32_error::io_error)
    }
}

impl Drop for NamedMutexGuard {
    fn drop(&mut self) {
        let _ = self.release_handle();
    }
}

#[cfg(test)]
mod tests;
