use std::fs::{self, OpenOptions};
use std::io::{self, Write};
use std::os::windows::ffi::OsStrExt;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering};
use std::thread;
use std::time::{Duration, SystemTime, UNIX_EPOCH};

use windows::core::PCWSTR;
use windows::Win32::Storage::FileSystem::{
    MoveFileExW, ReplaceFileW, MOVEFILE_REPLACE_EXISTING, MOVEFILE_WRITE_THROUGH,
    REPLACEFILE_IGNORE_ACL_ERRORS, REPLACEFILE_IGNORE_MERGE_ERRORS,
};

const STALE_TEMP_AGE: Duration = Duration::from_secs(10 * 60);
static TEMP_SEQUENCE: AtomicU64 = AtomicU64::new(1);

pub fn write_text_atomic(path: &Path, content: &str) -> io::Result<()> {
    write_bytes_atomic(path, content.as_bytes())
}

pub fn write_bytes_atomic(path: &Path, bytes: &[u8]) -> io::Result<()> {
    if let Some(parent) = path.parent() {
        if !parent.as_os_str().is_empty() {
            fs::create_dir_all(parent)?;
        }
    }
    remove_stale_temps(path);
    let temp = unique_temp_path(path);
    let result = (|| {
        let mut file = OpenOptions::new()
            .write(true)
            .create_new(true)
            .open(&temp)?;
        file.write_all(bytes)?;
        file.sync_data()?;
        drop(file);
        replace(&temp, path)
    })();
    if temp.exists() {
        let _ = fs::remove_file(temp);
    }
    result
}

fn unique_temp_path(path: &Path) -> PathBuf {
    let nanos = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default()
        .as_nanos();
    let sequence = TEMP_SEQUENCE.fetch_add(1, Ordering::Relaxed);
    let mut name = path.as_os_str().to_os_string();
    name.push(format!(
        ".tmp.{:x}{:x}{:x}",
        crate::process::current_process_id(),
        nanos,
        sequence
    ));
    PathBuf::from(name)
}

fn remove_stale_temps(path: &Path) {
    let Some(parent) = path.parent() else {
        return;
    };
    let Some(file_name) = path.file_name() else {
        return;
    };
    let Ok(entries) = fs::read_dir(parent) else {
        return;
    };
    let mut prefix = file_name.to_os_string();
    prefix.push(".tmp.");
    for entry in entries.flatten() {
        if !entry
            .file_name()
            .to_string_lossy()
            .starts_with(prefix.to_string_lossy().as_ref())
        {
            continue;
        }
        let stale = entry
            .metadata()
            .and_then(|metadata| metadata.modified())
            .is_ok_and(|modified| {
                SystemTime::now()
                    .duration_since(modified)
                    .is_ok_and(|age| age > STALE_TEMP_AGE)
            });
        if stale {
            let _ = fs::remove_file(entry.path());
        }
    }
}

fn replace(temp: &Path, target: &Path) -> io::Result<()> {
    const BACKOFF_MS: [u64; 3] = [20, 50, 80];
    if target.exists() {
        for attempt in 0_u32..4 {
            match replace_file(temp, target) {
                Ok(()) => return Ok(()),
                Err(_) if attempt < BACKOFF_MS.len() as u32 => {
                    thread::sleep(Duration::from_millis(BACKOFF_MS[attempt as usize]));
                }
                Err(_) => break,
            }
        }
    }
    let mut attempt = 0_u32;
    loop {
        match move_file(temp, target) {
            Ok(()) => return Ok(()),
            Err(error) if attempt == BACKOFF_MS.len() as u32 => return Err(error),
            Err(_) => {
                thread::sleep(Duration::from_millis(BACKOFF_MS[attempt as usize]));
                attempt += 1;
            }
        }
    }
}

fn replace_file(temp: &Path, target: &Path) -> io::Result<()> {
    let temp = wide(temp);
    let target = wide(target);
    // SAFETY: Oba řetězce jsou null-terminated UTF-16; záloha a výjimky nejsou potřeba.
    unsafe {
        ReplaceFileW(
            PCWSTR(target.as_ptr()),
            PCWSTR(temp.as_ptr()),
            PCWSTR::null(),
            REPLACEFILE_IGNORE_MERGE_ERRORS | REPLACEFILE_IGNORE_ACL_ERRORS,
            None,
            None,
        )
    }
    .map_err(|error| io::Error::from_raw_os_error(error.code().0))
}

fn move_file(temp: &Path, target: &Path) -> io::Result<()> {
    let temp = wide(temp);
    let target = wide(target);
    // SAFETY: Oba řetězce jsou null-terminated UTF-16; příznaky povolují atomickou záměnu.
    unsafe {
        MoveFileExW(
            PCWSTR(temp.as_ptr()),
            PCWSTR(target.as_ptr()),
            MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH,
        )
    }
    .map_err(|error| io::Error::from_raw_os_error(error.code().0))
}

fn wide(path: &Path) -> Vec<u16> {
    path.as_os_str()
        .encode_wide()
        .chain(std::iter::once(0))
        .collect()
}
