//! Reads one Task Scheduler XML command without materializing its full text in managed code.

use std::ffi::OsString;
use std::io::Read;
use std::os::windows::ffi::OsStringExt;
use std::path::PathBuf;

const MAX_FILE_BYTES: u64 = 1024 * 1024;
const OPEN_TAG: &[u16] = &[
    0x003C, 0x0043, 0x006F, 0x006D, 0x006D, 0x0061, 0x006E, 0x0064, 0x003E,
];
const CLOSE_TAG: &[u16] = &[
    0x003C, 0x002F, 0x0043, 0x006F, 0x006D, 0x006D, 0x0061, 0x006E, 0x0064, 0x003E,
];
const QUOTE: u16 = 0x0022;

pub fn read_command(path: &[u16]) -> Option<String> {
    let path = PathBuf::from(OsString::from_wide(path));
    let file = std::fs::File::open(path).ok()?;
    let expected = file.metadata().ok()?.len();
    if expected > MAX_FILE_BYTES {
        return None;
    }
    let mut bytes = Vec::with_capacity(expected as usize + 1);
    file.take(MAX_FILE_BYTES + 1).read_to_end(&mut bytes).ok()?;
    if bytes.len() as u64 > MAX_FILE_BYTES {
        return None;
    }
    let units = decode_units(&bytes)?;
    let open = index_of_tag(&units, OPEN_TAG)?;
    let close = index_of_tag(&units, CLOSE_TAG)?;
    let start = open + OPEN_TAG.len();
    if close <= start {
        return Some(String::new());
    }
    let decoded = crate::clixml::html_decode(&units[start..close])?;
    let trimmed = crate::upgrade_table::trim(&decoded);
    let begin = trimmed.iter().position(|&unit| unit != QUOTE).unwrap_or(0);
    let end = trimmed
        .iter()
        .rposition(|&unit| unit != QUOTE)
        .map_or(begin, |at| at + 1);
    String::from_utf16(&trimmed[begin..end]).ok()
}

fn decode_units(bytes: &[u8]) -> Option<Vec<u16>> {
    if bytes.starts_with(&[0xFF, 0xFE]) {
        return decode_utf16(&bytes[2..], true);
    }
    if bytes.starts_with(&[0xFE, 0xFF]) {
        return decode_utf16(&bytes[2..], false);
    }
    let utf8 = bytes.strip_prefix(&[0xEF, 0xBB, 0xBF]).unwrap_or(bytes);
    std::str::from_utf8(utf8)
        .ok()
        .map(|text| text.encode_utf16().collect())
}

fn decode_utf16(bytes: &[u8], little_endian: bool) -> Option<Vec<u16>> {
    if !bytes.len().is_multiple_of(2) {
        return None;
    }
    let mut units = Vec::with_capacity(bytes.len() / 2);
    for pair in bytes.as_chunks::<2>().0 {
        units.push(if little_endian {
            u16::from_le_bytes([pair[0], pair[1]])
        } else {
            u16::from_be_bytes([pair[0], pair[1]])
        });
    }
    if char::decode_utf16(units.iter().copied()).all(|unit| unit.is_ok()) {
        Some(units)
    } else {
        None
    }
}

fn index_of_tag(units: &[u16], tag: &[u16]) -> Option<usize> {
    let mut offset = 0;
    while offset + tag.len() <= units.len() {
        let relative = units[offset..]
            .iter()
            .position(|&unit| ascii_lower(unit) == ascii_lower(tag[0]))?;
        let start = offset + relative;
        if start + tag.len() <= units.len()
            && units[start..start + tag.len()]
                .iter()
                .zip(tag)
                .all(|(&unit, &wanted)| ascii_lower(unit) == ascii_lower(wanted))
        {
            return Some(start);
        }
        offset = start + 1;
    }
    None
}

fn ascii_lower(unit: u16) -> u16 {
    if (0x0041..=0x005A).contains(&unit) {
        unit + 0x0020
    } else {
        unit
    }
}
