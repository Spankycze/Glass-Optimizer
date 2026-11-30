use std::collections::VecDeque;
use std::fs::OpenOptions;
use std::io::{Read, Seek, SeekFrom};
use std::os::windows::fs::OpenOptionsExt;
use windows::Win32::Storage::FileSystem::{FILE_SHARE_DELETE, FILE_SHARE_READ, FILE_SHARE_WRITE};

const MAX_TAIL_BYTES: i32 = 64 * 1024 * 1024;
const MAX_TAIL_LINES: i32 = 1_000_000;
pub(crate) const MAGIC: [u8; 4] = *b"LTL1";

fn cancelled(cancel: *const i32) -> bool {
    !cancel.is_null() && unsafe { std::ptr::read_volatile(cancel) } != 0
}

fn empty_payload() -> Vec<u8> {
    let mut payload = Vec::with_capacity(8);
    payload.extend_from_slice(&MAGIC);
    payload.extend_from_slice(&0u32.to_le_bytes());
    payload
}

fn push_line<'a>(lines: &mut VecDeque<&'a [u8]>, line: &'a [u8], max_lines: usize) {
    lines.push_back(line);
    if lines.len() > max_lines {
        lines.pop_front();
    }
}

pub(crate) fn read_tail(
    path: &str,
    max_bytes: i32,
    max_lines: i32,
    cancel: *const i32,
) -> Option<Vec<u8>> {
    if path.is_empty()
        || path.contains('\0')
        || max_bytes > MAX_TAIL_BYTES
        || max_lines > MAX_TAIL_LINES
    {
        return None;
    }
    if max_lines <= 0 || cancelled(cancel) {
        return Some(empty_payload());
    }

    let mut options = OpenOptions::new();
    options
        .read(true)
        .share_mode((FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE).0);
    let mut file = options.open(path).ok()?;
    let end = file.metadata().ok()?.len();
    if end == 0 {
        return Some(empty_payload());
    }

    let window = i64::from(max_bytes).max(4096) as u64;
    let lower = end.saturating_sub(window);
    let length = usize::try_from(end - lower).ok()?;
    file.seek(SeekFrom::Start(lower)).ok()?;

    let mut data = Vec::with_capacity(length);
    let mut scan = [0u8; 64 * 1024];
    while data.len() < length {
        if cancelled(cancel) {
            return None;
        }
        let wanted = scan.len().min(length - data.len());
        let read = file.read(&mut scan[..wanted]).ok()?;
        if read == 0 {
            break;
        }
        data.extend_from_slice(&scan[..read]);
    }
    if cancelled(cancel) {
        return None;
    }
    if data.is_empty() {
        return Some(empty_payload());
    }

    let mut content = data.as_slice();
    if lower > 0 {
        content = match content.iter().position(|byte| *byte == b'\n') {
            Some(index) => &content[index + 1..],
            None => &[],
        };
        if content.is_empty() {
            // The managed fallback emits one empty record for a clipped window
            // that contains no complete line.
            let mut payload = Vec::with_capacity(12);
            payload.extend_from_slice(&MAGIC);
            payload.extend_from_slice(&1u32.to_le_bytes());
            payload.extend_from_slice(&0u32.to_le_bytes());
            return Some(payload);
        }
    }

    let max_lines = max_lines as usize;
    let mut lines = VecDeque::with_capacity(max_lines.min(content.len()));
    let mut line_start = 0usize;
    for (index, byte) in content.iter().enumerate() {
        if *byte != b'\n' {
            continue;
        }
        let mut line_end = index;
        if line_end > line_start && content[line_end - 1] == b'\r' {
            line_end -= 1;
        }
        push_line(&mut lines, &content[line_start..line_end], max_lines);
        line_start = index + 1;
    }
    if line_start < content.len() {
        push_line(&mut lines, &content[line_start..], max_lines);
    }

    let count = u32::try_from(lines.len()).ok()?;
    let mut payload = Vec::with_capacity(8 + content.len() + lines.len() * 4);
    payload.extend_from_slice(&MAGIC);
    payload.extend_from_slice(&count.to_le_bytes());
    for line in lines {
        let length = u32::try_from(line.len()).ok()?;
        payload.extend_from_slice(&length.to_le_bytes());
        payload.extend_from_slice(line);
    }
    Some(payload)
}

pub(crate) fn read_recent_lines(
    path: &str,
    wanted: i32,
    max_bytes: i32,
    cancel: *const i32,
) -> Option<Vec<u8>> {
    const MAX_REVERSE_BYTES: i32 = 16 * 1024 * 1024;

    if path.is_empty()
        || path.contains('\0')
        || wanted <= 0
        || wanted > MAX_TAIL_LINES
        || max_bytes <= 0
        || max_bytes > MAX_REVERSE_BYTES
    {
        return None;
    }

    let mut options = OpenOptions::new();
    options
        .read(true)
        .share_mode((FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE).0);
    let mut file = options.open(path).ok()?;
    let end = file.metadata().ok()?.len();
    if end == 0 {
        return Some(empty_payload());
    }
    if cancelled(cancel) {
        return None;
    }

    let mut pos = end;
    let mut chunks = Vec::new();
    let mut line_count = 0usize;
    let mut total = 0usize;
    while pos > 0 && line_count <= wanted as usize {
        if cancelled(cancel) {
            return None;
        }
        let take = usize::try_from(pos.min(64 * 1024)).ok()?;
        pos -= take as u64;
        file.seek(SeekFrom::Start(pos)).ok()?;

        let mut buf = vec![0u8; take];
        let mut filled = 0usize;
        while filled < take {
            if cancelled(cancel) {
                return None;
            }
            let read = file.read(&mut buf[filled..]).ok()?;
            if read == 0 {
                break;
            }
            filled += read;
        }
        buf.truncate(filled);
        total = total.checked_add(buf.len())?;
        if total > max_bytes as usize {
            return None;
        }
        line_count += buf.iter().filter(|byte| **byte == b'\n').count();
        chunks.push(buf);
    }
    if cancelled(cancel) {
        return None;
    }

    let mut all = Vec::with_capacity(total);
    for chunk in chunks.iter().rev() {
        all.extend_from_slice(chunk);
    }

    let max_lines = wanted as usize;
    let mut lines = VecDeque::with_capacity(max_lines.min(all.len()));
    let mut line_start = 0usize;
    for (index, byte) in all.iter().enumerate() {
        if *byte != b'\n' {
            continue;
        }
        let mut line_end = index;
        if line_end > line_start && all[line_end - 1] == b'\r' {
            line_end -= 1;
        }
        let line = &all[line_start..line_end];
        if !line.is_empty() {
            push_line(&mut lines, line, max_lines);
        }
        line_start = index + 1;
    }
    if line_start < all.len() {
        let line = &all[line_start..];
        if !line.is_empty() {
            push_line(&mut lines, line, max_lines);
        }
    }

    let count = u32::try_from(lines.len()).ok()?;
    let mut payload = Vec::with_capacity(8 + all.len() + lines.len() * 4);
    payload.extend_from_slice(&MAGIC);
    payload.extend_from_slice(&count.to_le_bytes());
    for line in lines {
        let length = u32::try_from(line.len()).ok()?;
        payload.extend_from_slice(&length.to_le_bytes());
        payload.extend_from_slice(line);
    }
    Some(payload)
}
