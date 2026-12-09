#[derive(Clone, Copy)]
pub(super) enum JournalEncoding {
    Utf32Le,
    Utf32Be,
    Utf16Le,
    Utf16Be,
    Utf8Bom,
    Utf8,
}

/// Delší BOM musí být otestován dřív než jeho prefix (`FF FE 00 00` před `FF FE`).
pub(super) const BOM_TABLE: [(JournalEncoding, &[u8]); 5] = [
    (JournalEncoding::Utf32Le, &[0xFF, 0xFE, 0x00, 0x00]),
    (JournalEncoding::Utf32Be, &[0x00, 0x00, 0xFE, 0xFF]),
    (JournalEncoding::Utf16Le, &[0xFF, 0xFE]),
    (JournalEncoding::Utf16Be, &[0xFE, 0xFF]),
    (JournalEncoding::Utf8Bom, &[0xEF, 0xBB, 0xBF]),
];

pub(super) fn detect_journal_encoding(bytes: &[u8]) -> (JournalEncoding, usize) {
    for (encoding, bom) in BOM_TABLE {
        if bytes.starts_with(bom) {
            return (encoding, bom.len());
        }
    }
    (JournalEncoding::Utf8, 0)
}

pub(super) fn decode_journal_bytes_strict(bytes: &[u8]) -> Option<String> {
    let (encoding, skip) = detect_journal_encoding(bytes);
    let payload = &bytes[skip..];
    match encoding {
        JournalEncoding::Utf32Le => decode_utf32_strict(payload, true),
        JournalEncoding::Utf32Be => decode_utf32_strict(payload, false),
        JournalEncoding::Utf16Le => decode_utf16_strict(payload, true),
        JournalEncoding::Utf16Be => decode_utf16_strict(payload, false),
        JournalEncoding::Utf8Bom | JournalEncoding::Utf8 => decode_utf8_strict(payload),
    }
}

pub(super) fn decode_utf8_strict(payload: &[u8]) -> Option<String> {
    std::str::from_utf8(payload).ok().map(str::to_owned)
}

pub(super) fn decode_utf16_strict(payload: &[u8], little_endian: bool) -> Option<String> {
    if !payload.len().is_multiple_of(2) {
        return None;
    }
    let (chunks, _) = payload.as_chunks::<2>();
    let units = chunks.iter().map(|&arr| {
        if little_endian {
            u16::from_le_bytes(arr)
        } else {
            u16::from_be_bytes(arr)
        }
    });
    let mut out = String::with_capacity(chunks.len());
    for decoded in char::decode_utf16(units) {
        let ch = decoded.ok()?;
        out.push(ch);
    }
    Some(out)
}

pub(super) fn decode_utf32_strict(payload: &[u8], little_endian: bool) -> Option<String> {
    if !payload.len().is_multiple_of(4) {
        return None;
    }
    let (chunks, _) = payload.as_chunks::<4>();
    let mut out = String::with_capacity(chunks.len());
    for &arr in chunks {
        let code_point = if little_endian {
            u32::from_le_bytes(arr)
        } else {
            u32::from_be_bytes(arr)
        };
        let ch = char::from_u32(code_point)?;
        out.push(ch);
    }
    Some(out)
}
