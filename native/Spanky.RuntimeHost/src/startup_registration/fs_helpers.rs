use super::*;

pub(crate) fn resolve_runtime_host() -> PathBuf {
    let host = paths::runtime_host_path();
    if host.is_absolute() || host.as_os_str().is_empty() {
        host
    } else {
        std::env::current_dir().map_or(host.clone(), |directory| directory.join(host))
    }
}

pub(crate) fn run_command(executable: &Path, argument: &str) -> String {
    format!("\"{}\" {argument}", executable.display())
}

pub(crate) fn process_detail(result: &crate::process_runner::ProcessResult) -> String {
    if result.stderr.is_empty() {
        result.stdout.clone()
    } else {
        result.stderr.clone()
    }
}

pub(crate) fn contains_ignore_case(source: &str, value: &str) -> bool {
    let source: Vec<u16> = source.encode_utf16().collect();
    let value: Vec<u16> = value.encode_utf16().collect();
    // SAFETY: Oba UTF-16 slice žijí po celé dobu porovnání.
    unsafe { FindStringOrdinal(FIND_FROMSTART, &source, &value, true) >= 0 }
}

pub(crate) fn absolute_path(path: &Path) -> io::Result<PathBuf> {
    std::path::absolute(path)
}

pub(crate) fn path_text(path: &Path) -> io::Result<&str> {
    path.to_str().ok_or_else(|| {
        io::Error::new(
            io::ErrorKind::InvalidInput,
            "executable path is not valid Unicode",
        )
    })
}

pub(crate) fn escape_xml(value: &str) -> String {
    value
        .replace('&', "&amp;")
        .replace('<', "&lt;")
        .replace('>', "&gt;")
        .replace('"', "&quot;")
        .replace('\'', "&apos;")
}

pub(crate) fn write_utf16_atomic(path: &Path, value: &str) -> io::Result<()> {
    let mut bytes = Vec::with_capacity(2 + value.len() * 2);
    bytes.extend_from_slice(&[0xFF, 0xFE]);
    for unit in value.encode_utf16() {
        bytes.extend_from_slice(&unit.to_le_bytes());
    }
    atomic_file::write_bytes_atomic(path, &bytes)
}
