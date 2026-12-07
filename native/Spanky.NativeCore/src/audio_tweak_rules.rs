//! Pure validation and strict RFC 8259 JSON parsing rules for AudioEnhancementsTweakService
//! ownership journals and trusted MMDevices endpoint paths.
//! Ownership state transitions remain in `audio_enhancements_ownership.rs` and Win32 registry
//! enumeration remains in `audio_endpoints.rs`.

use std::collections::HashSet;
use std::fmt::Write as _;
use std::panic::catch_unwind;

use crate::read_bounded_utf16_units;

const MAX_JOURNAL_BYTES: usize = 512 * 1024;
const MAX_JOURNAL_ENTRIES: usize = 1024;
const MAX_JSON_DEPTH: usize = 64;
const MAX_PATH_UNITS: usize = 1024;

const RENDER_PREFIX: &str =
    "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\MMDevices\\Audio\\Render\\";
const CAPTURE_PREFIX: &str =
    "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\MMDevices\\Audio\\Capture\\";

pub(crate) const JOURNAL_OK: i32 = 0;
pub(crate) const JOURNAL_ERR_OVERSIZED: i32 = 1;
pub(crate) const JOURNAL_ERR_INVALID_UTF8: i32 = 2;
pub(crate) const JOURNAL_ERR_INVALID_JSON: i32 = 3;
pub(crate) const JOURNAL_ERR_INVALID_COUNT: i32 = 4;
pub(crate) const JOURNAL_ERR_ENTRY_NOT_OBJECT: i32 = 5;
pub(crate) const JOURNAL_ERR_DUPLICATE_OR_UNEXPECTED_FIELD: i32 = 6;
pub(crate) const JOURNAL_ERR_MISSING_OR_INVALID_FIELD: i32 = 7;
pub(crate) const JOURNAL_ERR_INCONSISTENT_MISSING_ORIGINAL: i32 = 8;
pub(crate) const JOURNAL_ERR_UNSAFE_OR_DUPLICATE_ENDPOINT: i32 = 9;

/// Writes a NUL-terminated UTF-8 string into `out_buf`.
/// Returns byte count `>= 0` on success, or `<= -2` indicating the required buffer capacity
/// (keeping `-1` exclusively reserved for errors/fallbacks).
///
/// # Safety
/// When `out_buf` is non-null, it must be valid for writes of `out_cap` bytes.
unsafe fn write_utf8_buffer(text: &str, out_buf: *mut u8, out_cap: usize) -> isize {
    let bytes = text.as_bytes();
    let required = bytes.len().saturating_add(1);
    if out_buf.is_null() || out_cap < required {
        return -(required.max(2) as isize);
    }
    if !bytes.is_empty() {
        std::ptr::copy_nonoverlapping(bytes.as_ptr(), out_buf, bytes.len());
    }
    *out_buf.add(bytes.len()) = 0;
    bytes.len() as isize
}

fn is_ascii_hex(byte: u8) -> bool {
    byte.is_ascii_hexdigit()
}

fn is_dashed_guid(bytes: &[u8]) -> bool {
    if bytes.len() != 36 {
        return false;
    }
    bytes.iter().enumerate().all(|(idx, &b)| match idx {
        8 | 13 | 18 | 23 => b == b'-',
        _ => is_ascii_hex(b),
    })
}

/// Validates .NET `Guid.TryParse` formats N, D, B, and P.
fn is_valid_guid(segment: &str) -> bool {
    let trimmed = segment.trim();
    let bytes = trimmed.as_bytes();
    match bytes.len() {
        // Format N: 32 hex digits
        32 => bytes.iter().all(|&b| is_ascii_hex(b)),
        // Format D: xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx
        36 => is_dashed_guid(bytes),
        // Format B / P: {D} or (D)
        38 => {
            ((bytes[0] == b'{' && bytes[37] == b'}') || (bytes[0] == b'(' && bytes[37] == b')'))
                && is_dashed_guid(&bytes[1..37])
        }
        _ => false,
    }
}

pub(crate) fn is_trusted_endpoint_path(path: &str) -> bool {
    if path.trim().is_empty() {
        return false;
    }
    let remaining = if path.len() >= RENDER_PREFIX.len()
        && path.is_char_boundary(RENDER_PREFIX.len())
        && path[..RENDER_PREFIX.len()].eq_ignore_ascii_case(RENDER_PREFIX)
    {
        &path[RENDER_PREFIX.len()..]
    } else if path.len() >= CAPTURE_PREFIX.len()
        && path.is_char_boundary(CAPTURE_PREFIX.len())
        && path[..CAPTURE_PREFIX.len()].eq_ignore_ascii_case(CAPTURE_PREFIX)
    {
        &path[CAPTURE_PREFIX.len()..]
    } else {
        return false;
    };

    let Some(sep) = remaining.find('\\') else {
        return false;
    };
    if sep == 0 {
        return false;
    }
    let guid_part = &remaining[..sep];
    let tail = &remaining[sep + 1..];
    tail.eq_ignore_ascii_case("FxProperties") && is_valid_guid(guid_part)
}

enum JsonValue {
    String(String),
    Bool(bool),
    Int32(i32),
    OtherNumber,
    Other,
}

struct JsonParser<'a> {
    bytes: &'a [u8],
    pos: usize,
}

impl<'a> JsonParser<'a> {
    fn new(text: &'a str) -> Self {
        Self {
            bytes: text.as_bytes(),
            pos: 0,
        }
    }

    fn peek(&self) -> Option<u8> {
        self.bytes.get(self.pos).copied()
    }

    fn skip_ws(&mut self) {
        while let Some(b) = self.peek() {
            if matches!(b, b' ' | b'\t' | b'\r' | b'\n') {
                self.pos += 1;
            } else {
                break;
            }
        }
    }

    fn expect_byte(&mut self, expected: u8) -> Result<(), i32> {
        if self.peek() == Some(expected) {
            self.pos += 1;
            Ok(())
        } else {
            Err(JOURNAL_ERR_INVALID_JSON)
        }
    }

    fn parse_hex4(&mut self) -> Result<u16, i32> {
        if self.pos + 4 > self.bytes.len() {
            return Err(JOURNAL_ERR_INVALID_JSON);
        }
        let mut value = 0u16;
        for i in 0..4 {
            let digit = match self.bytes[self.pos + i] {
                b'0'..=b'9' => (self.bytes[self.pos + i] - b'0') as u16,
                b'a'..=b'f' => (self.bytes[self.pos + i] - b'a' + 10) as u16,
                b'A'..=b'F' => (self.bytes[self.pos + i] - b'A' + 10) as u16,
                _ => return Err(JOURNAL_ERR_INVALID_JSON),
            };
            value = (value << 4) | digit;
        }
        self.pos += 4;
        Ok(value)
    }

    fn parse_string(&mut self) -> Result<String, i32> {
        self.expect_byte(b'"')?;
        let mut out = String::new();
        while self.pos < self.bytes.len() {
            let b = self.bytes[self.pos];
            match b {
                b'"' => {
                    self.pos += 1;
                    return Ok(out);
                }
                b'\\' => {
                    self.pos += 1;
                    let Some(&esc) = self.bytes.get(self.pos) else {
                        return Err(JOURNAL_ERR_INVALID_JSON);
                    };
                    self.pos += 1;
                    match esc {
                        b'"' => out.push('"'),
                        b'\\' => out.push('\\'),
                        b'/' => out.push('/'),
                        b'b' => out.push('\u{0008}'),
                        b'f' => out.push('\u{000C}'),
                        b'n' => out.push('\n'),
                        b'r' => out.push('\r'),
                        b't' => out.push('\t'),
                        b'u' => {
                            let code = self.parse_hex4()?;
                            if (0xD800..=0xDBFF).contains(&code) {
                                // High surrogate must be followed by \uDC00..=\uDFFF
                                if self.pos + 2 > self.bytes.len()
                                    || self.bytes[self.pos] != b'\\'
                                    || self.bytes[self.pos + 1] != b'u'
                                {
                                    return Err(JOURNAL_ERR_INVALID_JSON);
                                }
                                self.pos += 2;
                                let low = self.parse_hex4()?;
                                if !(0xDC00..=0xDFFF).contains(&low) {
                                    return Err(JOURNAL_ERR_INVALID_JSON);
                                }
                                let combined = 0x10000
                                    + (((code as u32 - 0xD800) << 10) | (low as u32 - 0xDC00));
                                let Some(ch) = char::from_u32(combined) else {
                                    return Err(JOURNAL_ERR_INVALID_JSON);
                                };
                                out.push(ch);
                            } else if (0xDC00..=0xDFFF).contains(&code) {
                                return Err(JOURNAL_ERR_INVALID_JSON);
                            } else {
                                let Some(ch) = char::from_u32(code as u32) else {
                                    return Err(JOURNAL_ERR_INVALID_JSON);
                                };
                                out.push(ch);
                            }
                        }
                        _ => return Err(JOURNAL_ERR_INVALID_JSON),
                    }
                }
                0x00..=0x1F => return Err(JOURNAL_ERR_INVALID_JSON),
                _ => {
                    // Advance by one valid UTF-8 scalar from the validated `&str` slice.
                    let rest = std::str::from_utf8(&self.bytes[self.pos..])
                        .map_err(|_| JOURNAL_ERR_INVALID_JSON)?;
                    let Some(ch) = rest.chars().next() else {
                        return Err(JOURNAL_ERR_INVALID_JSON);
                    };
                    out.push(ch);
                    self.pos += ch.len_utf8();
                }
            }
        }
        Err(JOURNAL_ERR_INVALID_JSON)
    }

    fn parse_number(&mut self) -> Result<JsonValue, i32> {
        let start = self.pos;
        if self.peek() == Some(b'-') {
            self.pos += 1;
        }
        match self.peek() {
            Some(b'0') => {
                self.pos += 1;
                if self.peek().is_some_and(|b| b.is_ascii_digit()) {
                    return Err(JOURNAL_ERR_INVALID_JSON);
                }
            }
            Some(b'1'..=b'9') => {
                self.pos += 1;
                while self.peek().is_some_and(|b| b.is_ascii_digit()) {
                    self.pos += 1;
                }
            }
            _ => return Err(JOURNAL_ERR_INVALID_JSON),
        }

        let mut is_plain_int = true;
        if self.peek() == Some(b'.') {
            is_plain_int = false;
            self.pos += 1;
            if !self.peek().is_some_and(|b| b.is_ascii_digit()) {
                return Err(JOURNAL_ERR_INVALID_JSON);
            }
            while self.peek().is_some_and(|b| b.is_ascii_digit()) {
                self.pos += 1;
            }
        }
        if matches!(self.peek(), Some(b'e' | b'E')) {
            is_plain_int = false;
            self.pos += 1;
            if matches!(self.peek(), Some(b'+' | b'-')) {
                self.pos += 1;
            }
            if !self.peek().is_some_and(|b| b.is_ascii_digit()) {
                return Err(JOURNAL_ERR_INVALID_JSON);
            }
            while self.peek().is_some_and(|b| b.is_ascii_digit()) {
                self.pos += 1;
            }
        }

        if is_plain_int {
            let raw = std::str::from_utf8(&self.bytes[start..self.pos])
                .map_err(|_| JOURNAL_ERR_INVALID_JSON)?;
            match raw.parse::<i32>() {
                Ok(n) => Ok(JsonValue::Int32(n)),
                Err(_) => Ok(JsonValue::OtherNumber),
            }
        } else {
            Ok(JsonValue::OtherNumber)
        }
    }

    fn parse_literal(&mut self, literal: &[u8]) -> Result<(), i32> {
        if self.bytes.get(self.pos..self.pos + literal.len()) == Some(literal) {
            self.pos += literal.len();
            Ok(())
        } else {
            Err(JOURNAL_ERR_INVALID_JSON)
        }
    }

    fn skip_value(&mut self, depth: usize) -> Result<(), i32> {
        if depth > MAX_JSON_DEPTH {
            return Err(JOURNAL_ERR_INVALID_JSON);
        }
        self.skip_ws();
        match self.peek() {
            Some(b'"') => {
                let _ = self.parse_string()?;
                Ok(())
            }
            Some(b't') => self.parse_literal(b"true"),
            Some(b'f') => self.parse_literal(b"false"),
            Some(b'n') => self.parse_literal(b"null"),
            Some(b'-' | b'0'..=b'9') => {
                let _ = self.parse_number()?;
                Ok(())
            }
            Some(b'[') => {
                self.pos += 1;
                self.skip_ws();
                if self.peek() == Some(b']') {
                    self.pos += 1;
                    return Ok(());
                }
                loop {
                    self.skip_value(depth + 1)?;
                    self.skip_ws();
                    match self.peek() {
                        Some(b',') => self.pos += 1,
                        Some(b']') => {
                            self.pos += 1;
                            return Ok(());
                        }
                        _ => return Err(JOURNAL_ERR_INVALID_JSON),
                    }
                }
            }
            Some(b'{') => {
                self.pos += 1;
                self.skip_ws();
                if self.peek() == Some(b'}') {
                    self.pos += 1;
                    return Ok(());
                }
                loop {
                    self.skip_ws();
                    let _ = self.parse_string()?;
                    self.skip_ws();
                    self.expect_byte(b':')?;
                    self.skip_value(depth + 1)?;
                    self.skip_ws();
                    match self.peek() {
                        Some(b',') => self.pos += 1,
                        Some(b'}') => {
                            self.pos += 1;
                            return Ok(());
                        }
                        _ => return Err(JOURNAL_ERR_INVALID_JSON),
                    }
                }
            }
            _ => Err(JOURNAL_ERR_INVALID_JSON),
        }
    }

    fn parse_scalar_or_skip(&mut self, depth: usize) -> Result<JsonValue, i32> {
        self.skip_ws();
        match self.peek() {
            Some(b'"') => Ok(JsonValue::String(self.parse_string()?)),
            Some(b't') => {
                self.parse_literal(b"true")?;
                Ok(JsonValue::Bool(true))
            }
            Some(b'f') => {
                self.parse_literal(b"false")?;
                Ok(JsonValue::Bool(false))
            }
            Some(b'-' | b'0'..=b'9') => self.parse_number(),
            _ => {
                self.skip_value(depth)?;
                Ok(JsonValue::Other)
            }
        }
    }
}

struct JournalEntry {
    path: String,
    existed: bool,
    value: i32,
}

fn parse_journal_bytes(input: &[u8], allow_utf8_bom: bool) -> Result<String, i32> {
    if input.len() > MAX_JOURNAL_BYTES {
        return Err(JOURNAL_ERR_OVERSIZED);
    }

    let payload = if allow_utf8_bom && input.starts_with(&[0xEF, 0xBB, 0xBF]) {
        &input[3..]
    } else {
        input
    };

    let json = std::str::from_utf8(payload).map_err(|_| JOURNAL_ERR_INVALID_UTF8)?;

    // First validate full JSON syntax up front to match `JsonDocument.Parse(json)`
    // so syntax errors anywhere in the document always report INVALID_JSON.
    {
        let mut syntax_check = JsonParser::new(json);
        syntax_check.skip_value(0)?;
        syntax_check.skip_ws();
        if syntax_check.pos != syntax_check.bytes.len() {
            return Err(JOURNAL_ERR_INVALID_JSON);
        }
    }

    let mut parser = JsonParser::new(json);
    parser.skip_ws();
    if parser.peek() != Some(b'[') {
        return Err(JOURNAL_ERR_INVALID_COUNT);
    }
    parser.pos += 1;
    parser.skip_ws();
    if parser.peek() == Some(b']') {
        return Err(JOURNAL_ERR_INVALID_COUNT);
    }

    let mut entries: Vec<JournalEntry> = Vec::new();
    let mut seen_paths: HashSet<String> = HashSet::new();

    loop {
        parser.skip_ws();
        if parser.peek() != Some(b'{') {
            return Err(JOURNAL_ERR_ENTRY_NOT_OBJECT);
        }
        parser.pos += 1;
        parser.skip_ws();

        let mut seen_path_field = false;
        let mut seen_existed_field = false;
        let mut seen_value_field = false;
        let mut path_val: Option<String> = None;
        let mut existed_val: Option<bool> = None;
        let mut value_val: Option<i32> = None;

        if parser.peek() != Some(b'}') {
            loop {
                parser.skip_ws();
                let key = parser.parse_string()?;
                parser.skip_ws();
                parser.expect_byte(b':')?;
                let val = parser.parse_scalar_or_skip(2)?;

                match key.as_str() {
                    "Path" => {
                        if seen_path_field {
                            return Err(JOURNAL_ERR_DUPLICATE_OR_UNEXPECTED_FIELD);
                        }
                        seen_path_field = true;
                        if let JsonValue::String(s) = val {
                            path_val = Some(s);
                        }
                    }
                    "Existed" => {
                        if seen_existed_field {
                            return Err(JOURNAL_ERR_DUPLICATE_OR_UNEXPECTED_FIELD);
                        }
                        seen_existed_field = true;
                        if let JsonValue::Bool(b) = val {
                            existed_val = Some(b);
                        }
                    }
                    "Value" => {
                        if seen_value_field {
                            return Err(JOURNAL_ERR_DUPLICATE_OR_UNEXPECTED_FIELD);
                        }
                        seen_value_field = true;
                        if let JsonValue::Int32(n) = val {
                            value_val = Some(n);
                        }
                    }
                    _ => return Err(JOURNAL_ERR_DUPLICATE_OR_UNEXPECTED_FIELD),
                }

                parser.skip_ws();
                match parser.peek() {
                    Some(b',') => parser.pos += 1,
                    Some(b'}') => break,
                    _ => return Err(JOURNAL_ERR_INVALID_JSON),
                }
            }
        }
        parser.expect_byte(b'}')?;

        let (Some(path), Some(existed), Some(value)) = (path_val, existed_val, value_val) else {
            return Err(JOURNAL_ERR_MISSING_OR_INVALID_FIELD);
        };
        if !existed && value != 0 {
            return Err(JOURNAL_ERR_INCONSISTENT_MISSING_ORIGINAL);
        }
        if !is_trusted_endpoint_path(&path) {
            return Err(JOURNAL_ERR_UNSAFE_OR_DUPLICATE_ENDPOINT);
        }
        let dedup_key = path.to_ascii_lowercase();
        if !seen_paths.insert(dedup_key) {
            return Err(JOURNAL_ERR_UNSAFE_OR_DUPLICATE_ENDPOINT);
        }

        entries.push(JournalEntry {
            path,
            existed,
            value,
        });
        if entries.len() > MAX_JOURNAL_ENTRIES {
            return Err(JOURNAL_ERR_INVALID_COUNT);
        }

        parser.skip_ws();
        match parser.peek() {
            Some(b',') => parser.pos += 1,
            Some(b']') => break,
            _ => return Err(JOURNAL_ERR_INVALID_JSON),
        }
    }

    let mut out = String::with_capacity(entries.len() * 128);
    for entry in &entries {
        let existed_digit = if entry.existed { '1' } else { '0' };
        let _ = writeln!(out, "{}\t{}\t{}", entry.path, existed_digit, entry.value);
    }
    Ok(out)
}

#[no_mangle]
pub extern "C" fn spanky_audio_is_trusted_endpoint_path(path: *const u16) -> i32 {
    catch_unwind(|| {
        if path.is_null() {
            return 0;
        }
        // SAFETY: caller provides null or a NUL-terminated UTF-16 string.
        let Some(units) = (unsafe { read_bounded_utf16_units(path, MAX_PATH_UNITS) }) else {
            return -1;
        };
        let text = String::from_utf16_lossy(&units);
        i32::from(is_trusted_endpoint_path(&text))
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_audio_parse_journal_utf8(
    input: *const u8,
    input_len: usize,
    allow_utf8_bom: u8,
    out_buf: *mut u8,
    out_cap: usize,
    out_status: *mut i32,
) -> isize {
    catch_unwind(|| {
        if out_status.is_null() || allow_utf8_bom > 1 {
            return -1;
        }
        // SAFETY: `out_status` is verified non-null.
        unsafe {
            *out_status = -1;
        }
        if input_len > MAX_JOURNAL_BYTES {
            // SAFETY: `out_status` is verified non-null.
            unsafe {
                *out_status = JOURNAL_ERR_OVERSIZED;
            }
            return 0;
        }
        let bytes = if input_len == 0 {
            &[]
        } else {
            if input.is_null() {
                return -1;
            }
            // SAFETY: `input` is non-null and valid for `input_len` readable bytes.
            unsafe { std::slice::from_raw_parts(input, input_len) }
        };

        match parse_journal_bytes(bytes, allow_utf8_bom == 1) {
            Ok(tsv) => {
                // SAFETY: `out_status` is verified non-null.
                unsafe {
                    *out_status = JOURNAL_OK;
                }
                // SAFETY: `write_utf8_buffer` validates `out_buf` and `out_cap`.
                unsafe { write_utf8_buffer(&tsv, out_buf, out_cap) }
            }
            Err(status) => {
                // SAFETY: `out_status` is verified non-null.
                unsafe {
                    *out_status = status;
                }
                0
            }
        }
    })
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    const VALID_RENDER: &str = r"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{11111111-1111-1111-1111-111111111111}\FxProperties";
    const VALID_CAPTURE: &str = r"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture\{33333333-3333-3333-3333-333333333333}\FxProperties";

    fn to_utf16z(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    #[test]
    fn trusted_endpoint_path_accepts_render_and_capture_guids_and_rejects_tampered() {
        assert!(is_trusted_endpoint_path(VALID_RENDER));
        assert!(is_trusted_endpoint_path(VALID_CAPTURE));
        assert!(is_trusted_endpoint_path(
            r"software\microsoft\windows\currentversion\mmdevices\audio\render\11111111-1111-1111-1111-111111111111\fxproperties"
        ));
        assert!(is_trusted_endpoint_path(
            r"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\11111111111111111111111111111111\FxProperties"
        ));
        assert!(is_trusted_endpoint_path(
            r"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture\(11111111-1111-1111-1111-111111111111)\FxProperties"
        ));

        assert!(!is_trusted_endpoint_path(""));
        assert!(!is_trusted_endpoint_path(r"SOFTWARE\Unrelated\Key"));
        assert!(!is_trusted_endpoint_path(
            r"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\other"
        ));
        assert!(!is_trusted_endpoint_path(
            r"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{11111111-1111-1111-1111-111111111111}\FxProperties\Extra"
        ));
        assert!(!is_trusted_endpoint_path(
            r"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\not-a-guid\FxProperties"
        ));

        let valid_w = to_utf16z(VALID_RENDER);
        let invalid_w = to_utf16z(r"SOFTWARE\Unrelated\Key");
        assert_eq!(spanky_audio_is_trusted_endpoint_path(valid_w.as_ptr()), 1);
        assert_eq!(spanky_audio_is_trusted_endpoint_path(invalid_w.as_ptr()), 0);
        assert_eq!(spanky_audio_is_trusted_endpoint_path(std::ptr::null()), 0);
    }

    #[test]
    fn valid_journal_roundtrip_and_utf8_bom_handling() {
        let json = r#"[{"Path":"SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\MMDevices\\Audio\\Render\\{11111111-1111-1111-1111-111111111111}\\FxProperties","Existed":false,"Value":0},{"Path":"SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\MMDevices\\Audio\\Capture\\{33333333-3333-3333-3333-333333333333}\\FxProperties","Existed":true,"Value":9}]"#;

        let tsv = parse_journal_bytes(json.as_bytes(), false).expect("valid journal");
        let lines: Vec<&str> = tsv.lines().collect();
        assert_eq!(lines.len(), 2);
        assert_eq!(lines[0], format!("{VALID_RENDER}\t0\t0"));
        assert_eq!(lines[1], format!("{VALID_CAPTURE}\t1\t9"));

        let mut with_bom = vec![0xEF, 0xBB, 0xBF];
        with_bom.extend_from_slice(json.as_bytes());
        assert!(parse_journal_bytes(&with_bom, true).is_ok());
        assert_eq!(
            parse_journal_bytes(&with_bom, false),
            Err(JOURNAL_ERR_INVALID_JSON)
        );
    }

    #[test]
    fn malformed_and_unsafe_journals_are_strictly_rejected() {
        let ep_escaped = VALID_RENDER.replace('\\', "\\\\");
        let valid_one = format!(r#"[{{"Path":"{ep_escaped}","Existed":false,"Value":0}}]"#);

        assert_eq!(
            parse_journal_bytes(b"[]", false),
            Err(JOURNAL_ERR_INVALID_COUNT)
        );
        assert_eq!(
            parse_journal_bytes(b"null", false),
            Err(JOURNAL_ERR_INVALID_COUNT)
        );
        assert_eq!(
            parse_journal_bytes(b"[{]", false),
            Err(JOURNAL_ERR_INVALID_JSON)
        );
        assert_eq!(
            parse_journal_bytes(format!(r#"[{{"Path":"{ep_escaped}"}}]"#).as_bytes(), false),
            Err(JOURNAL_ERR_MISSING_OR_INVALID_FIELD)
        );
        assert_eq!(
            parse_journal_bytes(
                format!(r#"[{{"Path":"{ep_escaped}","Existed":false}}]"#).as_bytes(),
                false
            ),
            Err(JOURNAL_ERR_MISSING_OR_INVALID_FIELD)
        );
        assert_eq!(
            parse_journal_bytes(
                valid_one
                    .replace(r#""Existed":false"#, r#""Existed":false,"Existed":true"#)
                    .as_bytes(),
                false
            ),
            Err(JOURNAL_ERR_DUPLICATE_OR_UNEXPECTED_FIELD)
        );
        assert_eq!(
            parse_journal_bytes(
                valid_one
                    .replace(r#""Value":0"#, r#""Value":0,"Unknown":true"#)
                    .as_bytes(),
                false
            ),
            Err(JOURNAL_ERR_DUPLICATE_OR_UNEXPECTED_FIELD)
        );
        // Duplicate endpoint path (case-insensitive)
        let dup = format!(
            r#"[{{"Path":"{ep_escaped}","Existed":false,"Value":0}},{{"Path":"{}","Existed":false,"Value":0}}]"#,
            ep_escaped.to_ascii_lowercase()
        );
        assert_eq!(
            parse_journal_bytes(dup.as_bytes(), false),
            Err(JOURNAL_ERR_UNSAFE_OR_DUPLICATE_ENDPOINT)
        );
        // Inconsistent missing original (!Existed && Value != 0)
        let inconsistent = format!(r#"[{{"Path":"{ep_escaped}","Existed":false,"Value":7}}]"#);
        assert_eq!(
            parse_journal_bytes(inconsistent.as_bytes(), false),
            Err(JOURNAL_ERR_INCONSISTENT_MISSING_ORIGINAL)
        );
        // Untrusted path
        let untrusted = r#"[{"Path":"SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\MMDevices\\Audio\\Render\\other","Existed":false,"Value":0}]"#;
        assert_eq!(
            parse_journal_bytes(untrusted.as_bytes(), false),
            Err(JOURNAL_ERR_UNSAFE_OR_DUPLICATE_ENDPOINT)
        );
        // Float value rejected
        let float_val = format!(r#"[{{"Path":"{ep_escaped}","Existed":true,"Value":1.0}}]"#);
        assert_eq!(
            parse_journal_bytes(float_val.as_bytes(), false),
            Err(JOURNAL_ERR_MISSING_OR_INVALID_FIELD)
        );
        // UTF-16 LE / BE BOM and invalid UTF-8 rejected
        assert_eq!(
            parse_journal_bytes(&[0xFF, 0xFE, b'[', 0x00], true),
            Err(JOURNAL_ERR_INVALID_UTF8)
        );
        assert_eq!(
            parse_journal_bytes(&[0xFE, 0xFF, 0x00, b'['], true),
            Err(JOURNAL_ERR_INVALID_UTF8)
        );
        assert_eq!(
            parse_journal_bytes(&[b'[', 0xFF, b']'], true),
            Err(JOURNAL_ERR_INVALID_UTF8)
        );
    }

    #[test]
    fn journal_ffi_enforces_size_limit_and_two_step_buffer() {
        let ep_escaped = VALID_RENDER.replace('\\', "\\\\");
        let valid_one = format!(r#"[{{"Path":"{ep_escaped}","Existed":true,"Value":42}}]"#);

        // Exact 512 KiB with trailing spaces is accepted
        let mut exact_limit = valid_one.as_bytes().to_vec();
        exact_limit.resize(MAX_JOURNAL_BYTES, b' ');
        let mut status = -1;
        let need = spanky_audio_parse_journal_utf8(
            exact_limit.as_ptr(),
            exact_limit.len(),
            1,
            std::ptr::null_mut(),
            0,
            &mut status,
        );
        assert_eq!(status, JOURNAL_OK);
        assert!(need < -1);
        let mut buf = vec![0u8; (-need) as usize];
        let written = spanky_audio_parse_journal_utf8(
            exact_limit.as_ptr(),
            exact_limit.len(),
            1,
            buf.as_mut_ptr(),
            buf.len(),
            &mut status,
        );
        assert_eq!(status, JOURNAL_OK);
        assert!(written > 0);
        assert_eq!(
            std::str::from_utf8(&buf[..written as usize]).ok(),
            Some(format!("{VALID_RENDER}\t1\t42\n").as_str())
        );

        // 512 KiB + 1 is rejected with JOURNAL_ERR_OVERSIZED
        let mut status2 = -1;
        let res = spanky_audio_parse_journal_utf8(
            exact_limit.as_ptr(),
            MAX_JOURNAL_BYTES + 1,
            1,
            std::ptr::null_mut(),
            0,
            &mut status2,
        );
        assert_eq!(res, 0);
        assert_eq!(status2, JOURNAL_ERR_OVERSIZED);
    }
}
