use super::*;

impl HardwareTelemetrySnapshotReader {
    pub fn new(path: PathBuf) -> Self {
        Self {
            path,
            state: Mutex::new(CacheState {
                checked: false,
                next_refresh: None,
                write_utc: None,
                length: 0,
                cached: None,
            }),
        }
    }

    pub fn read(&self) -> io::Result<Option<HardwareTelemetryBridgeSnapshot>> {
        let mut state = self
            .state
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner());
        let now = Instant::now();
        if state.checked && state.next_refresh.is_some_and(|next| now < next) {
            return Ok(state.cached.clone());
        }
        self.refresh_locked(&mut state, now)
    }

    /// OS-stamped write time of the last observed snapshot file; refreshed by
    /// `read`. Real wall-clock reference for freshness comparisons.
    pub fn last_write_utc(&self) -> Option<DotNetDateTime> {
        self.state
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner())
            .write_utc
    }

    pub(super) fn refresh_locked(
        &self,
        state: &mut CacheState,
        now: Instant,
    ) -> io::Result<Option<HardwareTelemetryBridgeSnapshot>> {
        let metadata = match fs::metadata(&self.path) {
            Ok(metadata) => metadata,
            Err(error) if error.kind() == io::ErrorKind::NotFound => {
                state.checked = true;
                state.next_refresh = Some(now + METADATA_REFRESH);
                state.write_utc = None;
                state.length = 0;
                state.cached = None;
                return Ok(None);
            }
            Err(error) => return Err(error),
        };
        let write_utc =
            DotNetDateTime::from_system_time(metadata.modified()?).ok_or_else(|| {
                io::Error::new(
                    io::ErrorKind::InvalidData,
                    "Hardware bridge timestamp is out of range",
                )
            })?;
        let length = metadata.len();
        state.checked = true;
        state.next_refresh = Some(Instant::now() + METADATA_REFRESH);
        if state.cached.is_some() && state.write_utc == Some(write_utc) && state.length == length {
            return Ok(state.cached.clone());
        }
        let file = OpenOptions::new()
            .read(true)
            .share_mode(FILE_SHARE_READ.0 | FILE_SHARE_WRITE.0 | FILE_SHARE_DELETE.0)
            .open(&self.path)?;
        let mut bytes = Vec::new();
        file.take(length.saturating_add(1))
            .read_to_end(&mut bytes)?;
        if bytes.len() as u64 != length {
            state.checked = false;
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "Hardware bridge snapshot changed while it was being read",
            ));
        }
        let snapshot: HardwareTelemetryBridgeSnapshot =
            serde_json::from_slice(&bytes).map_err(|error| {
                state.checked = false;
                io::Error::new(io::ErrorKind::InvalidData, error)
            })?;
        state.write_utc = Some(write_utc);
        state.length = length;
        state.cached = Some(snapshot.clone());
        Ok(Some(snapshot))
    }
}

impl SnapshotWriter {
    pub fn new() -> Self {
        let folder = paths::hardware_bridge_root();
        Self {
            temp_path: folder.join("hardware-telemetry-bridge.json.tmp"),
            final_path: folder.join("hardware-telemetry-bridge.json"),
            folder,
            ready: false,
        }
    }

    pub fn write(&mut self, snapshot: &HardwareTelemetryBridgeSnapshot) -> io::Result<u32> {
        let bytes = serde_json::to_vec(snapshot)
            .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
        self.write_temp(&bytes)?;
        self.commit()
    }

    pub(super) fn ensure_ready(&mut self) -> io::Result<()> {
        if self.ready {
            return Ok(());
        }
        fs::create_dir_all(&self.folder).map_err(|error| {
            io::Error::new(
                error.kind(),
                format!("HARDWARE_BRIDGE_SNAPSHOT_IO stage=ensure-directory: {error}"),
            )
        })?;
        self.ready = true;
        Ok(())
    }

    pub(super) fn write_temp(&mut self, bytes: &[u8]) -> io::Result<()> {
        self.ensure_ready()?;
        let result = self.write_temp_once(bytes);
        if result
            .as_ref()
            .is_err_and(|error| error.kind() == io::ErrorKind::NotFound)
        {
            self.ready = false;
            self.ensure_ready().map_err(|error| {
                io::Error::new(
                    error.kind(),
                    format!("HARDWARE_BRIDGE_SNAPSHOT_IO stage=recreate-directory: {error}"),
                )
            })?;
            return self.write_temp_once(bytes).map_err(|error| {
                io::Error::new(
                    error.kind(),
                    format!("HARDWARE_BRIDGE_SNAPSHOT_IO stage=retry-write-temp: {error}"),
                )
            });
        }
        result.map_err(|error| {
            io::Error::new(
                error.kind(),
                format!("HARDWARE_BRIDGE_SNAPSHOT_IO stage=write-temp: {error}"),
            )
        })
    }

    pub(super) fn write_temp_once(&self, bytes: &[u8]) -> io::Result<()> {
        let mut file = OpenOptions::new()
            .write(true)
            .create(true)
            .truncate(true)
            .share_mode(FILE_SHARE_READ.0)
            .open(&self.temp_path)?;
        file.write_all(bytes)?;
        file.flush()
    }

    pub(super) fn commit(&self) -> io::Result<u32> {
        let mut last_error = None;
        for attempt in 1..=RENAME_ATTEMPTS {
            match move_overwrite(&self.temp_path, &self.final_path) {
                Ok(()) => return Ok(attempt),
                Err(error) if is_retryable_move_error(&error) && attempt < RENAME_ATTEMPTS => {
                    thread::sleep(Duration::from_millis(BACKOFF_MS[(attempt - 1) as usize]));
                    last_error = Some(error);
                }
                Err(error) => {
                    return Err(io::Error::new(
                        error.kind(),
                        format!("HARDWARE_BRIDGE_SNAPSHOT_IO stage=atomic-move: {error}"),
                    ));
                }
            }
        }
        Err(io::Error::other(format!(
            "HARDWARE_BRIDGE_SNAPSHOT_IO stage=atomic-move: {}",
            last_error.map_or_else(
                || "unknown move failure".to_string(),
                |error| error.to_string()
            )
        )))
    }
}

impl Default for SnapshotWriter {
    fn default() -> Self {
        Self::new()
    }
}

pub(super) fn is_retryable_move_error(error: &io::Error) -> bool {
    error.kind() == io::ErrorKind::PermissionDenied
        || matches!(
            win32_error_code(error),
            Some(ERROR_ACCESS_DENIED) | Some(ERROR_SHARING_VIOLATION) | Some(ERROR_LOCK_VIOLATION)
        )
}

// Guard for errors that reach this classifier from outside `move_overwrite`:
// a windows-rs failure carries `HRESULT::from_win32` (0x80070005, -2147024891),
// so comparing bare Win32 numbers alone would miss it.
pub(super) fn win32_error_code(error: &io::Error) -> Option<i32> {
    error.raw_os_error().map(crate::win32_error::win32_code)
}

pub(super) fn move_overwrite(temp: &Path, target: &Path) -> io::Result<()> {
    let temp: Vec<u16> = temp
        .as_os_str()
        .encode_wide()
        .chain(std::iter::once(0))
        .collect();
    let target: Vec<u16> = target
        .as_os_str()
        .encode_wide()
        .chain(std::iter::once(0))
        .collect();
    // SAFETY: Oba řetězce jsou null-terminated UTF-16 a cíl leží ve stejném adresáři.
    unsafe {
        MoveFileExW(
            PCWSTR(temp.as_ptr()),
            PCWSTR(target.as_ptr()),
            MOVEFILE_REPLACE_EXISTING,
        )
    }
    .map_err(crate::win32_error::io_error)
}

pub fn registration_value(runtime_host_path: &Path) -> Option<String> {
    if runtime_host_path.as_os_str().is_empty() {
        return None;
    }
    let full = full_path(runtime_host_path)?;
    Some(format!("{}|{}", current_version(), full.display()))
}

pub fn is_trusted_source_path(runtime_host_path: &Path) -> bool {
    if runtime_host_path.as_os_str().is_empty() {
        return false;
    }
    let Some(full) = full_path(runtime_host_path) else {
        return false;
    };
    // The installer places the host in `Program Files\Spankyho Optimizer`, so
    // the comparison starts from the bare Program Files directory.
    [paths::program_files_base(), paths::program_files_x86_base()]
        .iter()
        .any(|root| {
            let approved = root
                .join("Spankyho Optimizer")
                .join("SpankyhoOptimizer.RuntimeHost.exe");
            full_path(&approved).is_some_and(|approved| paths_equal_ignore_case(&approved, &full))
        })
}

pub(super) fn full_path(path: &Path) -> Option<PathBuf> {
    // GetFullPathNameW expects a NUL-terminated input; without it the call
    // reads past the buffer and the returned path carries heap garbage
    // (28. 11.: the bridge stamp ended with garbage and never matched).
    let wide: Vec<u16> = path.as_os_str().encode_wide().chain(Some(0)).collect();
    let mut buffer = vec![0_u16; 32_768];
    let length = unsafe { GetFullPathNameW(PCWSTR(wide.as_ptr()), Some(&mut buffer), None) };
    if length == 0 || length as usize >= buffer.len() {
        return None;
    }
    Some(PathBuf::from(OsString::from_wide(
        &buffer[..length as usize],
    )))
}

pub(super) fn paths_equal_ignore_case(left: &Path, right: &Path) -> bool {
    let left: Vec<u16> = left.as_os_str().encode_wide().collect();
    let right: Vec<u16> = right.as_os_str().encode_wide().collect();
    // SAFETY: Oba UTF-16 řetězce zůstávají živé po celé dobu porovnání.
    let result = unsafe { CompareStringOrdinal(&left, &right, true) };
    result == CSTR_EQUAL
}

pub fn read_registration(path: &Path) -> io::Result<Option<String>> {
    const MAX_BYTES: usize = 32 * 1024;
    let mut file = match fs::File::open(path) {
        Ok(file) => file,
        // A missing stamp is a real "no registration" verdict, distinct from
        // an empty file: the bridge loop must keep running over one and the
        // provisioning may create the task on a fresh machine.
        Err(error) if error.kind() == io::ErrorKind::NotFound => return Ok(None),
        Err(error) => return Err(error),
    };
    let mut bytes = Vec::new();
    std::io::Read::by_ref(&mut file)
        .take((MAX_BYTES + 1) as u64)
        .read_to_end(&mut bytes)?;
    if bytes.len() > MAX_BYTES {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "hardware bridge registration exceeds the size limit",
        ));
    }
    let value = String::from_utf8(bytes)
        .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
    Ok(Some(value.trim().to_string()))
}

pub fn registration_matches(actual: &str, expected: &str) -> bool {
    let actual: Vec<u16> = actual.encode_utf16().collect();
    let expected: Vec<u16> = expected.encode_utf16().collect();
    // SAFETY: Oba UTF-16 řetězce zůstávají živé po celé dobu porovnání.
    let result = unsafe { CompareStringOrdinal(&actual, &expected, true) };
    result == CSTR_EQUAL
}
