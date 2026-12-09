use std::fs;
use std::io;

use super::MAX_OWNERSHIP_BYTES;
use crate::adaptive_power_types::{OwnershipJournal, PowerGuid};
use crate::atomic_file;
use crate::cancel::{CancellationToken, Cancelled};
use crate::paths;
use crate::sync::{self, PathFileGuard};

fn ownership_path() -> std::path::PathBuf {
    paths::program_data_root().join("ai-power-ownership.json")
}

pub(super) fn acquire_ownership(cancellation: &CancellationToken) -> io::Result<PathFileGuard> {
    sync::acquire_path_file_lock(&ownership_path(), cancellation)?
        .ok_or_else(|| io::Error::new(io::ErrorKind::Interrupted, Cancelled))
}

pub(super) fn ownership_key(scheme: &PowerGuid, setting: &str) -> String {
    format!(
        "{}|{}",
        scheme.to_string().to_ascii_lowercase(),
        setting.to_ascii_lowercase()
    )
}

pub(super) fn load_ownership() -> io::Result<OwnershipJournal> {
    let path = ownership_path();
    // Limit se kontroluje před čtením: bez toho si celý obsah bez ohledu na
    // velikost natáhne do paměti a teprve pak se zamítne.
    let declared_len = match fs::metadata(&path) {
        Ok(meta) => meta.len(),
        Err(error) if error.kind() == io::ErrorKind::NotFound => return Ok(OwnershipJournal::new()),
        Err(error) => return Err(error),
    };
    if declared_len > MAX_OWNERSHIP_BYTES {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "AI power ownership snapshot překračuje limit",
        ));
    }
    let bytes = match fs::read(&path) {
        Ok(bytes) => bytes,
        Err(error) if error.kind() == io::ErrorKind::NotFound => return Ok(OwnershipJournal::new()),
        Err(error) => return Err(error),
    };
    if bytes.len() as u64 > MAX_OWNERSHIP_BYTES {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "AI power ownership snapshot překračuje limit",
        ));
    }
    let loaded: OwnershipJournal = serde_json::from_slice(&bytes)
        .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
    let mut rows = OwnershipJournal::new();
    for (key, row) in loaded {
        if rows.insert(key.to_ascii_lowercase(), row).is_some() {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "AI power ownership snapshot obsahuje duplicitní GUID klíč",
            ));
        }
    }
    Ok(rows)
}

pub(in crate::adaptive_power) fn is_setting_suppressed(
    scheme: &PowerGuid,
    setting: &str,
) -> io::Result<bool> {
    let key = ownership_key(scheme, setting);
    Ok(load_ownership()?
        .get(&key)
        .is_some_and(|row| row.suppressed))
}

pub(super) fn save_ownership(rows: &OwnershipJournal) -> io::Result<()> {
    let bytes = serde_json::to_vec(rows)
        .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
    atomic_file::write_bytes_atomic(&ownership_path(), &bytes)
}
