//! Journal payload parsing: UTF-8/BOM handling, entry field rules, endpoint safety and
//! the tab-separated rendering the managed service consumes.

use std::collections::HashSet;
use std::fmt::Write as _;

use super::codes::{
    JOURNAL_ERR_DUPLICATE_OR_UNEXPECTED_FIELD, JOURNAL_ERR_ENTRY_NOT_OBJECT,
    JOURNAL_ERR_INCONSISTENT_MISSING_ORIGINAL, JOURNAL_ERR_INVALID_COUNT, JOURNAL_ERR_INVALID_JSON,
    JOURNAL_ERR_INVALID_UTF8, JOURNAL_ERR_MISSING_OR_INVALID_FIELD, JOURNAL_ERR_OVERSIZED,
    JOURNAL_ERR_UNSAFE_OR_DUPLICATE_ENDPOINT,
};
use super::endpoint::is_trusted_endpoint_path;
use super::json::{JsonParser, JsonValue};

pub(super) const MAX_JOURNAL_BYTES: usize = 512 * 1024;
const MAX_JOURNAL_ENTRIES: usize = 1024;

struct JournalEntry {
    path: String,
    existed: bool,
    value: i32,
}

pub(super) fn parse_journal_bytes(input: &[u8], allow_utf8_bom: bool) -> Result<String, i32> {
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
