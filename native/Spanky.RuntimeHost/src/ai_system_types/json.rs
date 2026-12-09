use std::fs;
use std::io;

use serde::{Deserialize, Serialize};

use crate::atomic_file;

pub(super) const MAX_JSON_BYTES: u64 = 4 * 1024 * 1024;

pub(crate) fn load_json<T: for<'de> Deserialize<'de>>(path: &std::path::Path) -> io::Result<T> {
    let bytes = read_bounded_stable(path)?;
    let decoded = decode_json_text(&bytes)?;
    serde_json::from_str(&decoded)
        .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))
}

/// C# persistence reader přijímá UTF-8/UTF-16/UTF-32 s BOM. RuntimeHost tuto
/// kompatibilitu potřebuje i pro historii akcí vzniklou v dřívějším procesu.
fn decode_json_text(bytes: &[u8]) -> io::Result<String> {
    if bytes.starts_with(&[0xEF, 0xBB, 0xBF]) {
        return String::from_utf8(bytes[3..].to_vec())
            .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error));
    }
    if bytes.starts_with(&[0xFF, 0xFE, 0x00, 0x00]) {
        return decode_utf32(bytes, true);
    }
    if bytes.starts_with(&[0x00, 0x00, 0xFE, 0xFF]) {
        return decode_utf32(bytes, false);
    }
    if bytes.starts_with(&[0xFF, 0xFE]) {
        return decode_utf16(bytes, true);
    }
    if bytes.starts_with(&[0xFE, 0xFF]) {
        return decode_utf16(bytes, false);
    }
    String::from_utf8(bytes.to_vec())
        .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))
}

fn decode_utf16(bytes: &[u8], little_endian: bool) -> io::Result<String> {
    let payload = &bytes[2..];
    if !payload.len().is_multiple_of(2) {
        return Err(invalid("AI runtime UTF-16 JSON has an odd byte length"));
    }
    let units = payload
        .as_chunks::<2>()
        .0
        .iter()
        .map(|pair| {
            if little_endian {
                u16::from_le_bytes([pair[0], pair[1]])
            } else {
                u16::from_be_bytes([pair[0], pair[1]])
            }
        })
        .collect::<Vec<_>>();
    String::from_utf16(&units).map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))
}

fn decode_utf32(bytes: &[u8], little_endian: bool) -> io::Result<String> {
    let payload = &bytes[4..];
    if !payload.len().is_multiple_of(4) {
        return Err(invalid("AI runtime UTF-32 JSON has an invalid byte length"));
    }
    let mut text = String::with_capacity(payload.len() / 4);
    for chunk in payload.as_chunks::<4>().0 {
        let value = if little_endian {
            u32::from_le_bytes([chunk[0], chunk[1], chunk[2], chunk[3]])
        } else {
            u32::from_be_bytes([chunk[0], chunk[1], chunk[2], chunk[3]])
        };
        let character = char::from_u32(value)
            .ok_or_else(|| invalid("AI runtime UTF-32 JSON contains an invalid scalar"))?;
        text.push(character);
    }
    Ok(text)
}

pub(crate) fn read_bounded_stable(path: &std::path::Path) -> io::Result<Vec<u8>> {
    let metadata = fs::metadata(path)?;
    if metadata.len() > MAX_JSON_BYTES {
        return Err(invalid("AI runtime JSON exceeds the size limit"));
    }
    let first = fs::read(path)?;
    if first.len() as u64 > MAX_JSON_BYTES {
        return Err(invalid("AI runtime JSON exceeds the size limit"));
    }
    // Druhé čtení je pro ownership journal závazné: atomický replace může
    // dokončit mezi metadata a prvním read a nesmíme rozhodnout z mezistavu.
    let second = fs::read(path)?;
    if first != second {
        return Err(invalid("AI runtime JSON changed during read"));
    }
    Ok(first)
}

pub(crate) fn save_json<T: Serialize + ?Sized>(
    path: &std::path::Path,
    value: &T,
) -> io::Result<()> {
    let json = serde_json::to_vec_pretty(value)
        .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
    if json.len() as u64 > MAX_JSON_BYTES {
        return Err(invalid("AI runtime JSON exceeds the size limit"));
    }
    atomic_file::write_bytes_atomic(path, &json)?;
    let readback = fs::read(path)?;
    if readback != json {
        return Err(invalid(
            "AI runtime JSON read-back differs from the durable write",
        ));
    }
    Ok(())
}

pub(super) fn invalid(message: impl Into<String>) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, message.into())
}
