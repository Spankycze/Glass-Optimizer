use std::cmp::Ordering;
use std::path::Path;
use windows::core::PCWSTR;
use windows::Win32::Foundation::{
    CloseHandle, GetLastError, ERROR_FILE_NOT_FOUND, ERROR_NO_MORE_FILES, ERROR_PATH_NOT_FOUND,
    HANDLE,
};
use windows::Win32::Storage::FileSystem::{
    CreateFileW, FindClose, FindFirstFileW, FindNextFileW, GetFileAttributesW, ReadFile,
    FILE_ATTRIBUTE_DIRECTORY, FILE_ATTRIBUTE_NORMAL, FILE_FLAG_SEQUENTIAL_SCAN, FILE_SHARE_DELETE,
    FILE_SHARE_READ, FILE_SHARE_WRITE, INVALID_FILE_ATTRIBUTES, OPEN_EXISTING, WIN32_FIND_DATAW,
};

const MAX_NAMES: usize = 64;
const MAX_ROOTS: usize = 64;
const MAX_NAME_UNITS: usize = 256;
const MAX_ROOT_UNITS: usize = 32_767;
const MAX_LIST_UNITS: usize = 2 * 1024 * 1024;
const MAX_DIRECTORY_ENTRIES: usize = 4096;
const MAX_MANIFEST_BYTES: usize = 4 * 1024 * 1024;
const MAX_OUTPUT_BYTES: usize = 1024 * 1024;
const GENERIC_READ: u32 = 0x8000_0000;
const FIND_NAME_UNITS: usize = 260;

#[derive(Clone, Copy)]
struct Version {
    parts: [u32; 4],
    count: usize,
}

impl Version {
    fn component(self, index: usize) -> i64 {
        if index < self.count {
            i64::from(self.parts[index])
        } else {
            -1
        }
    }

    fn compare(self, other: Self) -> Ordering {
        for index in 0..4 {
            let order = self.component(index).cmp(&other.component(index));
            if order != Ordering::Equal {
                return order;
            }
        }
        Ordering::Equal
    }

    fn text(self) -> String {
        let mut text = self.parts[0].to_string();
        text.push('.');
        text.push_str(&self.parts[1].to_string());
        if self.count >= 3 {
            text.push('.');
            text.push_str(&self.parts[2].to_string());
        }
        if self.count == 4 {
            text.push('.');
            text.push_str(&self.parts[3].to_string());
        }
        text
    }
}

fn parse_component(value: &str) -> Option<u32> {
    let value = value.trim_matches(|ch: char| ch.is_ascii_whitespace());
    let (negative, digits) = match value.as_bytes().first() {
        Some(b'+') => (false, &value[1..]),
        Some(b'-') => (true, &value[1..]),
        _ => (false, value),
    };
    if digits.is_empty() || !digits.bytes().all(|byte| byte.is_ascii_digit()) {
        return None;
    }
    let mut parsed = 0u32;
    for byte in digits.bytes() {
        parsed = parsed
            .checked_mul(10)?
            .checked_add(u32::from(byte - b'0'))?;
        if parsed > i32::MAX as u32 {
            return None;
        }
    }
    if negative && parsed != 0 {
        return None;
    }
    Some(parsed)
}

fn parse_version(value: &str) -> Option<Version> {
    let mut parts = [0u32; 4];
    let mut count = 0usize;
    for component in value.split('.') {
        if count == parts.len() {
            return None;
        }
        parts[count] = parse_component(component)?;
        count += 1;
    }
    (count == 2 || count == 3 || count == 4).then_some(Version { parts, count })
}

fn newer(candidate: Version, best: &mut Option<Version>) {
    if best.is_none_or(|current| candidate.compare(current) == Ordering::Greater) {
        *best = Some(candidate);
    }
}

fn cancelled(cancel: *const i32) -> bool {
    !cancel.is_null() && unsafe { std::ptr::read_volatile(cancel) } != 0
}

fn parse_list(wide: &[u16], count: usize, max_item_units: usize) -> Option<Vec<String>> {
    let mut values = Vec::with_capacity(count);
    let mut offset = 0usize;
    for _ in 0..count {
        let units = wide.get(offset..)?.iter().position(|unit| *unit == 0)?;
        if units == 0 || units > max_item_units {
            return None;
        }
        values.push(String::from_utf16(&wide[offset..offset + units]).ok()?);
        offset += units + 1;
    }
    (offset == wide.len()).then_some(values)
}

fn valid_module_name(name: &str) -> bool {
    name != "."
        && name != ".."
        && name.encode_utf16().count() <= MAX_NAME_UNITS
        && !name.chars().any(|ch| {
            ch.is_control() || matches!(ch, '\\' | '/' | ':' | '*' | '?' | '"' | '<' | '>' | '|')
        })
}

fn encode(path: &str) -> Vec<u16> {
    path.encode_utf16().chain(std::iter::once(0)).collect()
}

fn drive_absolute(path: &str) -> bool {
    let bytes = path.as_bytes();
    bytes.len() >= 3 && bytes[0].is_ascii_alphabetic() && bytes[1] == b':' && bytes[2] == b'\\'
}

fn verbatim_safe(path: &str) -> bool {
    path.split('\\')
        .all(|part| part != "." && part != ".." && !part.ends_with('.') && !part.ends_with(' '))
}

fn api_path(path: &Path) -> Option<String> {
    let text = path.as_os_str().to_str()?;
    let normalized = text.replace('/', "\\");
    if normalized.starts_with("\\\\?\\") || normalized.starts_with("\\\\.\\") {
        return Some(normalized);
    }
    if normalized.encode_utf16().count() < 248 {
        return Some(normalized);
    }
    if !verbatim_safe(&normalized) {
        return None;
    }
    if let Some(unc) = normalized.strip_prefix("\\\\") {
        Some(format!("\\\\?\\UNC\\{unc}"))
    } else if drive_absolute(&normalized) {
        Some(format!("\\\\?\\{normalized}"))
    } else {
        None
    }
}

fn directory_exists(path: &Path) -> Option<bool> {
    let wide = encode(&api_path(path)?);
    let attributes = unsafe { GetFileAttributesW(PCWSTR(wide.as_ptr())) };
    if attributes != INVALID_FILE_ATTRIBUTES {
        return Some(attributes & FILE_ATTRIBUTE_DIRECTORY.0 != 0);
    }
    match unsafe { GetLastError() } {
        ERROR_FILE_NOT_FOUND | ERROR_PATH_NOT_FOUND => Some(false),
        _ => None,
    }
}

fn file_exists(path: &Path) -> Option<bool> {
    let wide = encode(&api_path(path)?);
    let attributes = unsafe { GetFileAttributesW(PCWSTR(wide.as_ptr())) };
    if attributes != INVALID_FILE_ATTRIBUTES {
        return Some(attributes & FILE_ATTRIBUTE_DIRECTORY.0 == 0);
    }
    match unsafe { GetLastError() } {
        ERROR_FILE_NOT_FOUND | ERROR_PATH_NOT_FOUND => Some(false),
        _ => None,
    }
}

struct FindHandle(HANDLE);

impl Drop for FindHandle {
    fn drop(&mut self) {
        // SAFETY: rukojeť pochází z FindFirstFileW a ještě nebyla uzavřena.
        let _ = unsafe { FindClose(self.0) };
    }
}

struct FileHandle(HANDLE);

impl Drop for FileHandle {
    fn drop(&mut self) {
        // SAFETY: rukojeť pochází z CreateFileW a ještě nebyla uzavřena.
        let _ = unsafe { CloseHandle(self.0) };
    }
}

fn find_name(raw: &[u16; FIND_NAME_UNITS]) -> Option<String> {
    let end = raw.iter().position(|unit| *unit == 0)?;
    String::from_utf16(&raw[..end]).ok()
}

fn versions_in_directory(
    directory: &Path,
    name: &str,
    cancel: *const i32,
) -> Option<Option<Version>> {
    let directory = api_path(directory)?;
    let pattern = encode(&format!("{directory}\\*"));
    let mut entry = WIN32_FIND_DATAW::default();
    let handle = match unsafe { FindFirstFileW(PCWSTR(pattern.as_ptr()), &mut entry) } {
        Ok(handle) => FindHandle(handle),
        Err(error) => {
            if crate::event_log::win32_code(&error) != ERROR_FILE_NOT_FOUND.0 {
                return None;
            }
            return directory_exists(Path::new(&directory))?.then_some(None);
        }
    };
    let manifest_name = format!("{name}.psd1");
    let mut best = None;
    let mut entries = 0usize;
    loop {
        if cancelled(cancel) {
            return None;
        }
        entries += 1;
        if entries > MAX_DIRECTORY_ENTRIES {
            return None;
        }
        let child = find_name(&entry.cFileName)?;
        let version = parse_version(&child);
        if child != "."
            && child != ".."
            && entry.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY.0 != 0
            && version.is_some()
        {
            let version = version?;
            let manifest = Path::new(&directory).join(&child).join(&manifest_name);
            if file_exists(&manifest)? {
                newer(version, &mut best);
            }
        }
        if let Err(error) = unsafe { FindNextFileW(handle.0, &mut entry) } {
            if crate::event_log::win32_code(&error) == ERROR_NO_MORE_FILES.0 {
                return Some(best);
            }
            return None;
        }
    }
}

fn read_manifest(path: &Path, cancel: *const i32) -> Option<Vec<u8>> {
    let wide = encode(&api_path(path)?);
    let handle = unsafe {
        CreateFileW(
            PCWSTR(wide.as_ptr()),
            GENERIC_READ,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            None,
            OPEN_EXISTING,
            FILE_ATTRIBUTE_NORMAL | FILE_FLAG_SEQUENTIAL_SCAN,
            None,
        )
    }
    .ok()?;
    let handle = FileHandle(handle);
    let mut data = Vec::new();
    let mut scan = [0u8; 64 * 1024];
    loop {
        if cancelled(cancel) {
            return None;
        }
        let mut read = 0u32;
        // SAFETY: rukojeť je čitelná a scan zůstává zapisovatelná po celé volání.
        unsafe { ReadFile(handle.0, Some(&mut scan), Some(&mut read), None) }.ok()?;
        if read == 0 {
            return Some(data);
        }
        let read = read as usize;
        if data.len().saturating_add(read) > MAX_MANIFEST_BYTES {
            return None;
        }
        data.extend_from_slice(&scan[..read]);
    }
}

fn decode_utf32(bytes: &[u8], little_endian: bool) -> String {
    let mut text = String::new();
    let (chunks, remainder) = bytes.as_chunks::<4>();
    for chunk in chunks {
        let value = if little_endian {
            u32::from_le_bytes(*chunk)
        } else {
            u32::from_be_bytes(*chunk)
        };
        text.push(char::from_u32(value).unwrap_or('\u{fffd}'));
    }
    if !remainder.is_empty() {
        text.push('\u{fffd}');
    }
    text
}

fn decode_manifest(bytes: &[u8]) -> String {
    if bytes.starts_with(&[0xff, 0xfe, 0x00, 0x00]) {
        return decode_utf32(&bytes[4..], true);
    }
    if bytes.starts_with(&[0x00, 0x00, 0xfe, 0xff]) {
        return decode_utf32(&bytes[4..], false);
    }
    if bytes.starts_with(&[0xff, 0xfe]) {
        let units: Vec<u16> = bytes[2..]
            .as_chunks::<2>()
            .0
            .iter()
            .map(|chunk| u16::from_le_bytes(*chunk))
            .collect();
        return String::from_utf16_lossy(&units);
    }
    if bytes.starts_with(&[0xfe, 0xff]) {
        let units: Vec<u16> = bytes[2..]
            .as_chunks::<2>()
            .0
            .iter()
            .map(|chunk| u16::from_be_bytes(*chunk))
            .collect();
        return String::from_utf16_lossy(&units);
    }
    let utf8 = bytes.strip_prefix(&[0xef, 0xbb, 0xbf]).unwrap_or(bytes);
    String::from_utf8_lossy(utf8).into_owned()
}

fn regex_whitespace(ch: char) -> bool {
    matches!(
        ch,
        '\t'..='\r'
            | ' '
            | '\u{0085}'
            | '\u{00a0}'
            | '\u{1680}'
            | '\u{2000}'..='\u{200a}'
            | '\u{2028}'
            | '\u{2029}'
            | '\u{202f}'
            | '\u{205f}'
            | '\u{3000}'
    )
}

fn declared_version(text: &str) -> Option<Version> {
    const KEYWORD: &[u8] = b"ModuleVersion";
    let mut start = 0usize;
    while start <= text.len() {
        let rest = &text[start..];
        let trimmed = rest.trim_start_matches(regex_whitespace);
        if matches!(trimmed.chars().next(), Some('M' | 'm'))
            && trimmed.chars().take(KEYWORD.len()).any(|ch| !ch.is_ascii())
        {
            return None;
        }
        if trimmed
            .as_bytes()
            .get(..KEYWORD.len())
            .is_some_and(|prefix| prefix.eq_ignore_ascii_case(KEYWORD))
        {
            let tail = trimmed[KEYWORD.len()..].trim_start_matches(regex_whitespace);
            if let Some(after_equals) = tail.strip_prefix('=') {
                let after_equals = after_equals.trim_start_matches(regex_whitespace);
                let after_quote = after_equals.strip_prefix('\'')?;
                let end = after_quote.find('\'')?;
                let token = &after_quote[..end];
                if !token
                    .bytes()
                    .all(|byte| byte.is_ascii_digit() || byte == b'.')
                {
                    return None;
                }
                return parse_version(token);
            }
        }
        let newline = rest.find('\n')?;
        start += newline + 1;
    }
    None
}

fn scan_module(name: &str, roots: &[String], cancel: *const i32) -> Option<Option<Version>> {
    let mut best = None;
    for root in roots {
        if cancelled(cancel) {
            return None;
        }
        let directory = Path::new(root).join(name);
        if !directory_exists(&directory)? {
            continue;
        }
        if let Some(version) = versions_in_directory(&directory, name, cancel)? {
            newer(version, &mut best);
        }
        let manifest = directory.join(format!("{name}.psd1"));
        if file_exists(&manifest)? {
            let declared = declared_version(&decode_manifest(&read_manifest(&manifest, cancel)?))?;
            newer(declared, &mut best);
        }
    }
    Some(best)
}

pub fn resolve(
    names_wide: &[u16],
    name_count: usize,
    roots_wide: &[u16],
    root_count: usize,
    cancel: *const i32,
) -> Option<String> {
    if name_count == 0
        || name_count > MAX_NAMES
        || root_count == 0
        || root_count > MAX_ROOTS
        || names_wide.len() > MAX_LIST_UNITS
        || roots_wide.len() > MAX_LIST_UNITS
    {
        return None;
    }
    let names = parse_list(names_wide, name_count, MAX_NAME_UNITS)?;
    let roots = parse_list(roots_wide, root_count, MAX_ROOT_UNITS)?;
    if names.iter().any(|name| !valid_module_name(name))
        || roots
            .iter()
            .any(|root| !Path::new(root).is_absolute() || root.contains('\0'))
    {
        return None;
    }

    let mut text = String::new();
    for name in &names {
        if cancelled(cancel) {
            return None;
        }
        text.push_str(&crate::reg_values::cell(Some(name.clone())));
        text.push('\t');
        if let Some(version) = scan_module(name, &roots, cancel)? {
            text.push_str(&version.text());
        } else {
            text.push('-');
        }
        text.push('\n');
        if text.len() > MAX_OUTPUT_BYTES {
            return None;
        }
    }
    Some(text)
}
