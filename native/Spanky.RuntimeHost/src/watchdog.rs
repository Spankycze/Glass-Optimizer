use std::fs::{self, File, OpenOptions};
use std::io::Read;
use std::os::windows::fs::OpenOptionsExt;
use std::path::Path;

use windows::Win32::Storage::FileSystem::{FILE_SHARE_DELETE, FILE_SHARE_READ};

use crate::atomic_file::write_text_atomic;
use crate::native::NativeCore;
use crate::paths;
use crate::process::{self, ProcessIdentity};
use crate::time::{parse_heartbeat, DotNetDateTime, TICKS_PER_SECOND};

const MAX_HEARTBEAT_BYTES: usize = 96;
const MAX_AGENT_VERSION_BYTES: usize = 64;
const MAX_RESTART_REQUEST_BYTES: u64 = 64 * 1024;

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub struct Heartbeat {
    pub process_id: i32,
    pub reported_utc: DotNetDateTime,
    pub file_write_utc: DotNetDateTime,
}

pub fn read_heartbeat(path: &Path) -> Option<Heartbeat> {
    let file = OpenOptions::new()
        .read(true)
        .share_mode(FILE_SHARE_READ.0 | FILE_SHARE_DELETE.0)
        .open(path)
        .ok()?;
    let metadata = file.metadata().ok()?;
    if metadata.len() == 0 || metadata.len() > MAX_HEARTBEAT_BYTES as u64 {
        return None;
    }
    let mut bytes = Vec::with_capacity(MAX_HEARTBEAT_BYTES + 1);
    file.take(MAX_HEARTBEAT_BYTES as u64 + 1)
        .read_to_end(&mut bytes)
        .ok()?;
    if bytes.is_empty() || bytes.len() > MAX_HEARTBEAT_BYTES {
        return None;
    }
    let (process_id, reported_utc) = parse_heartbeat(&bytes)?;
    let file_write_utc = DotNetDateTime::from_system_time(metadata.modified().ok()?)?;
    Some(Heartbeat {
        process_id,
        reported_utc,
        file_write_utc,
    })
}

pub fn is_heartbeat_fresh(
    native: &NativeCore,
    path: &Path,
    now_utc: i64,
    max_age_ticks: i64,
) -> bool {
    let Some(heartbeat) = read_heartbeat(path) else {
        return false;
    };
    if !native
        .watchdog_heartbeat_fresh(heartbeat.file_write_utc.ticks(), now_utc, max_age_ticks)
        .unwrap_or(false)
        || !native
            .watchdog_heartbeat_fresh(heartbeat.reported_utc.ticks(), now_utc, max_age_ticks)
            .unwrap_or(false)
        || heartbeat.reported_utc.ticks()
            > heartbeat
                .file_write_utc
                .ticks()
                .saturating_add(2 * TICKS_PER_SECOND)
    {
        return false;
    }
    let Ok(Some(identity)) = process::try_process_identity(heartbeat.process_id as u32) else {
        return false;
    };
    identity_matches_heartbeat(native, &identity, heartbeat.reported_utc.ticks())
}

fn identity_matches_heartbeat(
    native: &NativeCore,
    identity: &ProcessIdentity,
    heartbeat_utc: i64,
) -> bool {
    (identity
        .name
        .eq_ignore_ascii_case("SpankyhoOptimizer.RuntimeHost")
        || identity.name.eq_ignore_ascii_case("SpankyhoOptimizer"))
        && native
            .watchdog_matches_process_start(identity.started_utc, heartbeat_utc)
            .unwrap_or(false)
}

pub fn write_heartbeat(
    native: &NativeCore,
    process_id: u32,
    last_utc: i64,
    force: bool,
) -> std::io::Result<Option<i64>> {
    let now = DotNetDateTime::utc_now();
    if !force
        && !native
            .watchdog_periodic_due(last_utc, now.ticks(), 10 * TICKS_PER_SECOND)
            .unwrap_or(true)
    {
        return Ok(None);
    }
    let path = paths::fan_agent_file("fan-agent-heartbeat.txt");
    if let Some(parent) = path.parent() {
        fs::create_dir_all(parent)?;
    }
    write_text_atomic(&path, &format!("{process_id}|{}", now.to_roundtrip()))?;
    Ok(Some(now.ticks()))
}

pub fn read_agent_version(path: &Path) -> std::io::Result<Option<String>> {
    let file = match OpenOptions::new()
        .read(true)
        .share_mode(FILE_SHARE_READ.0 | FILE_SHARE_DELETE.0)
        .open(path)
    {
        Ok(file) => file,
        Err(error) if error.kind() == std::io::ErrorKind::NotFound => return Ok(None),
        Err(error) => return Err(error),
    };
    let metadata = file.metadata()?;
    if metadata.len() == 0 || metadata.len() > MAX_AGENT_VERSION_BYTES as u64 {
        return Err(std::io::Error::new(
            std::io::ErrorKind::InvalidData,
            "Fan agent version is empty or exceeds the bounded input limit",
        ));
    }
    let mut bytes = Vec::with_capacity(MAX_AGENT_VERSION_BYTES + 1);
    file.take(MAX_AGENT_VERSION_BYTES as u64 + 1)
        .read_to_end(&mut bytes)?;
    if bytes.is_empty()
        || bytes.len() > MAX_AGENT_VERSION_BYTES
        || !bytes
            .iter()
            .all(|byte| *byte == b'.' || byte.is_ascii_digit())
    {
        return Err(std::io::Error::new(
            std::io::ErrorKind::InvalidData,
            "Fan agent version is malformed",
        ));
    }
    let text = std::str::from_utf8(&bytes)
        .map_err(|error| std::io::Error::new(std::io::ErrorKind::InvalidData, error))?;
    let parsed = Version::parse(text)
        .ok_or_else(|| std::io::Error::new(std::io::ErrorKind::InvalidData, "Invalid version"))?;
    if parsed.to_string() != text {
        return Err(std::io::Error::new(
            std::io::ErrorKind::InvalidData,
            "Fan agent version is not canonical",
        ));
    }
    Ok(Some(text.to_string()))
}

pub fn should_request_update(current_version: &str, running_version: &str) -> bool {
    if current_version.eq_ignore_ascii_case(running_version) {
        return false;
    }
    if running_version.trim().is_empty() {
        return true;
    }
    let Some(current) = Version::parse(current_version) else {
        return false;
    };
    let Some(running) = Version::parse(running_version) else {
        return true;
    };
    current > running
}

pub fn ensure_agent_updated(current_version: &str) -> std::io::Result<bool> {
    let running =
        read_agent_version(&paths::fan_agent_file("fan-agent-version.txt"))?.unwrap_or_default();
    if !should_request_update(current_version, &running) {
        return Ok(false);
    }
    request_agent_restart(current_version)?;
    Ok(true)
}

pub fn mark_agent_version_running(version: &str) -> std::io::Result<()> {
    let path = paths::fan_agent_file("fan-agent-version.txt");
    if let Some(parent) = path.parent() {
        fs::create_dir_all(parent)?;
    }
    write_text_atomic(&path, version)?;
    let restart = paths::fan_agent_file("fan-agent-restart.request");
    match fs::remove_file(restart) {
        Ok(()) => Ok(()),
        Err(error) if error.kind() == std::io::ErrorKind::NotFound => Ok(()),
        Err(error) => Err(error),
    }
}

pub fn request_agent_restart(version: &str) -> std::io::Result<()> {
    let path = paths::fan_agent_file("fan-agent-restart.request");
    if let Some(parent) = path.parent() {
        fs::create_dir_all(parent)?;
    }
    write_text_atomic(
        &path,
        &format!("{version}|{}", DotNetDateTime::utc_now().to_roundtrip()),
    )
}

pub fn consume_restart_request(path: &Path) -> std::io::Result<bool> {
    let file = match File::open(path) {
        Ok(file) => file,
        Err(error) if error.kind() == std::io::ErrorKind::NotFound => return Ok(false),
        Err(error) => return Err(error),
    };
    let metadata = file.metadata()?;
    if metadata.len() > MAX_RESTART_REQUEST_BYTES {
        return Err(std::io::Error::new(
            std::io::ErrorKind::InvalidData,
            "Fan agent restart request exceeds the bounded input limit",
        ));
    }
    let mut payload = String::new();
    file.take(MAX_RESTART_REQUEST_BYTES + 1)
        .read_to_string(&mut payload)?;
    if payload.trim().is_empty() {
        return Ok(false);
    }
    fs::remove_file(path)?;
    Ok(true)
}

#[derive(Clone, Copy, Debug, Eq, PartialEq, Ord, PartialOrd)]
pub struct Version {
    parts: [i32; 4],
}

impl Version {
    pub fn parse(value: &str) -> Option<Self> {
        let components = value.split('.').count();
        if !(2..=4).contains(&components) {
            return None;
        }
        let mut parts = [-1; 4];
        for (index, component) in value.split('.').enumerate() {
            if component.is_empty()
                || (component.len() > 1 && component.starts_with('0'))
                || !component.bytes().all(|byte| byte.is_ascii_digit())
            {
                return None;
            }
            parts[index] = component.parse::<i32>().ok()?;
        }
        Some(Self { parts })
    }

    pub fn major(self) -> i32 {
        self.parts[0]
    }

    pub fn minor(self) -> i32 {
        self.parts[1]
    }

    pub fn build(self) -> i32 {
        self.parts[2].max(0)
    }
}

impl std::fmt::Display for Version {
    fn fmt(&self, formatter: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        let mut count = 4;
        while count > 1 && self.parts[count - 1] < 0 {
            count -= 1;
        }
        for (index, part) in self.parts.iter().take(count).enumerate() {
            if index != 0 {
                formatter.write_str(".")?;
            }
            write!(formatter, "{part}")?;
        }
        Ok(())
    }
}
