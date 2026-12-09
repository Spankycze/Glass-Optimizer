use std::collections::VecDeque;
use std::fs::OpenOptions;
use std::io::{Read, Seek, SeekFrom};
use std::os::windows::fs::OpenOptionsExt;
use windows::Win32::Storage::FileSystem::{FILE_SHARE_DELETE, FILE_SHARE_READ, FILE_SHARE_WRITE};

const MAX_TAIL_BYTES: i32 = 64 * 1024 * 1024;
const MAX_TAIL_LINES: i32 = 1_000_000;
const MAX_REVERSE_BYTES: i32 = 16 * 1024 * 1024;
/// Backwards reads step through the file in windows of this size.
const CHUNK_BYTES: u64 = 64 * 1024;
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

/// One empty record, which is what the managed side expects from a clipped
/// window that contained no complete line.
fn single_empty_record() -> Vec<u8> {
    let mut payload = Vec::with_capacity(12);
    payload.extend_from_slice(&MAGIC);
    payload.extend_from_slice(&1u32.to_le_bytes());
    payload.extend_from_slice(&0u32.to_le_bytes());
    payload
}

/// A read-only handle that lets a writer keep appending while the tail is read.
fn open_shared_read(path: &str) -> Option<std::fs::File> {
    let mut options = OpenOptions::new();
    options
        .read(true)
        .share_mode((FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE).0);
    options.open(path).ok()
}

/// Fills `buffer` as far as the file answers, giving up on a cancelled read.
fn fill_from(file: &mut std::fs::File, buffer: &mut [u8], cancel: *const i32) -> Option<usize> {
    let mut filled = 0usize;
    while filled < buffer.len() {
        if cancelled(cancel) {
            return None;
        }
        let read = file.read(&mut buffer[filled..]).ok()?;
        if read == 0 {
            break;
        }
        filled += read;
    }
    Some(filled)
}

/// One line of `content` between `start` and the newline at `end`, without the
/// carriage return that precedes it.
fn line_text(content: &[u8], start: usize, end: usize) -> &[u8] {
    let end = if end > start && content[end - 1] == b'\r' {
        end - 1
    } else {
        end
    };
    &content[start..end]
}

fn push_line<'a>(
    lines: &mut VecDeque<&'a [u8]>,
    line: &'a [u8],
    max_lines: usize,
    keep_empty: bool,
) {
    if !keep_empty && line.is_empty() {
        return;
    }
    lines.push_back(line);
    if lines.len() > max_lines {
        lines.pop_front();
    }
}

/// Splits `content` into lines, keeping the last `max_lines`. `keep_empty`
/// mirrors the two callers: one reports blank records on purpose, the other
/// treats them as absent.
fn lines_of(content: &[u8], max_lines: usize, keep_empty: bool) -> VecDeque<&[u8]> {
    let mut lines = VecDeque::with_capacity(max_lines.min(content.len()));
    let mut line_start = 0usize;
    for (index, byte) in content.iter().enumerate() {
        if *byte != b'\n' {
            continue;
        }
        push_line(
            &mut lines,
            line_text(content, line_start, index),
            max_lines,
            keep_empty,
        );
        line_start = index + 1;
    }
    if line_start < content.len() {
        push_line(&mut lines, &content[line_start..], max_lines, keep_empty);
    }
    lines
}

/// The payload both readers emit: `MAGIC`, the line count and one
/// length-prefixed record per line.
fn encode_lines(lines: VecDeque<&[u8]>, capacity_hint: usize) -> Option<Vec<u8>> {
    let count = u32::try_from(lines.len()).ok()?;
    let mut payload = Vec::with_capacity(8 + capacity_hint + lines.len() * 4);
    payload.extend_from_slice(&MAGIC);
    payload.extend_from_slice(&count.to_le_bytes());
    for line in lines {
        let length = u32::try_from(line.len()).ok()?;
        payload.extend_from_slice(&length.to_le_bytes());
        payload.extend_from_slice(line);
    }
    Some(payload)
}

/// The window behind the first newline of a clipped read, or `None` when it
/// holds no complete line.
fn complete_lines(data: &[u8]) -> Option<&[u8]> {
    let tail = match data.iter().position(|byte| *byte == b'\n') {
        Some(index) => &data[index + 1..],
        None => &[],
    };
    (!tail.is_empty()).then_some(tail)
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

    let mut file = open_shared_read(path)?;
    let end = file.metadata().ok()?.len();
    if end == 0 {
        return Some(empty_payload());
    }

    let window = i64::from(max_bytes).max(4096) as u64;
    let lower = end.saturating_sub(window);
    let length = usize::try_from(end - lower).ok()?;
    file.seek(SeekFrom::Start(lower)).ok()?;

    let mut data = vec![0u8; length];
    let filled = fill_from(&mut file, &mut data, cancel)?;
    data.truncate(filled);
    if cancelled(cancel) {
        return None;
    }
    if data.is_empty() {
        return Some(empty_payload());
    }

    let content = if lower > 0 {
        match complete_lines(&data) {
            Some(content) => content,
            None => return Some(single_empty_record()),
        }
    } else {
        data.as_slice()
    };

    let max_lines = max_lines as usize;
    encode_lines(lines_of(content, max_lines, true), content.len())
}

/// The arguments both readers refuse outright.
fn recent_arguments_refused(path: &str, wanted: i32, max_bytes: i32) -> bool {
    path.is_empty()
        || path.contains('\0')
        || wanted <= 0
        || wanted > MAX_TAIL_LINES
        || max_bytes <= 0
        || max_bytes > MAX_REVERSE_BYTES
}

/// Reads backwards from `end` in windows until `wanted` newlines were seen or
/// the file starts, and hands back the bytes in file order with their count.
fn read_backwards(
    file: &mut std::fs::File,
    end: u64,
    wanted: usize,
    max_bytes: i32,
    cancel: *const i32,
) -> Option<(Vec<u8>, usize)> {
    let mut pos = end;
    let mut chunks = Vec::new();
    let mut line_count = 0usize;
    let mut total = 0usize;
    while pos > 0 && line_count <= wanted {
        if cancelled(cancel) {
            return None;
        }
        let take = usize::try_from(pos.min(CHUNK_BYTES)).ok()?;
        pos -= take as u64;
        file.seek(SeekFrom::Start(pos)).ok()?;

        let mut chunk = vec![0u8; take];
        let filled = fill_from(file, &mut chunk, cancel)?;
        chunk.truncate(filled);
        total = total.checked_add(chunk.len())?;
        if total > max_bytes as usize {
            return None;
        }
        line_count += chunk.iter().filter(|byte| **byte == b'\n').count();
        chunks.push(chunk);
    }

    let mut all = Vec::with_capacity(total);
    for chunk in chunks.iter().rev() {
        all.extend_from_slice(chunk);
    }
    Some((all, total))
}

pub(crate) fn read_recent_lines(
    path: &str,
    wanted: i32,
    max_bytes: i32,
    cancel: *const i32,
) -> Option<Vec<u8>> {
    if recent_arguments_refused(path, wanted, max_bytes) {
        return None;
    }

    let mut file = open_shared_read(path)?;
    let end = file.metadata().ok()?.len();
    if end == 0 {
        return Some(empty_payload());
    }
    if cancelled(cancel) {
        return None;
    }

    let (all, total) = read_backwards(&mut file, end, wanted as usize, max_bytes, cancel)?;
    if cancelled(cancel) {
        return None;
    }

    let lines = lines_of(&all, wanted as usize, false);
    encode_lines(lines, total)
}

#[cfg(test)]
mod tests;
