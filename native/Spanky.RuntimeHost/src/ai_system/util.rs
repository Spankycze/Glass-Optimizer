use std::fs::{self, File, OpenOptions};
use std::io::{self, Write};
use std::os::windows::fs::OpenOptionsExt;

use crate::cancel::CancellationToken;
use crate::paths;

pub(super) struct ExperimentLease {
    pub(super) _file: File,
}

impl ExperimentLease {
    pub(super) fn try_acquire() -> io::Result<Self> {
        let root = paths::local_app_data_root();
        fs::create_dir_all(&root)?;
        let path = root.join("ai-experiment-global.lock");
        let mut file = OpenOptions::new()
            .read(true)
            .write(true)
            .create(true)
            .truncate(true)
            .share_mode(0)
            .open(path)?;
        writeln!(file, "pid={}", std::process::id())?;
        file.flush()?;
        Ok(Self { _file: file })
    }
}

pub(super) fn item_key(kind: &str, id: &str) -> String {
    format!("{}\0{}", kind.to_ascii_lowercase(), id.to_ascii_lowercase())
}

pub(super) fn invalid(message: impl Into<String>) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, message.into())
}

pub(super) fn ensure_active(token: &CancellationToken) -> io::Result<()> {
    if token.is_cancelled() {
        Err(io::Error::new(
            io::ErrorKind::Interrupted,
            "AI operace byla zrušena",
        ))
    } else {
        Ok(())
    }
}
