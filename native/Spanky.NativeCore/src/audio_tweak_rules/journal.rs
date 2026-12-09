//! Audio tweak journal parsing.

use std::collections::HashSet;
use std::fmt::Write as _;

use super::codes::*;
use super::endpoint::*;
use super::json::*;

pub(super) struct JournalEntry {
    pub(super) path: String,
    pub(super) existed: bool,
    pub(super) value: i32,
}

pub(super) fn parse_journal_bytes(input: &[u8], allow_utf8_bom: bool) -> Result<String, i32> {
    if input.len() > MAX_JOURNAL_BYTES {
        return Err(JOURNAL_ERR_OVERSIZED);
    }
    let json = journal_json_text(input, allow_utf8_bom)?;
    validate_json_document(json)?;
    let entries = read_journal_entries(json)?;
    Ok(render_journal(&entries))
}

/// UTF-8 text of the journal, with an optional BOM stripped.
pub(super) fn journal_json_text(input: &[u8], allow_utf8_bom: bool) -> Result<&str, i32> {
    let payload = if allow_utf8_bom && input.starts_with(&[0xEF, 0xBB, 0xBF]) {
        &input[3..]
    } else {
        input
    };
    std::str::from_utf8(payload).map_err(|_| JOURNAL_ERR_INVALID_UTF8)
}

/// First validate full JSON syntax up front to match `JsonDocument.Parse(json)`
/// so syntax errors anywhere in the document always report INVALID_JSON.
pub(super) fn validate_json_document(json: &str) -> Result<(), i32> {
    let mut syntax_check = JsonParser::new(json);
    syntax_check.skip_value(0)?;
    syntax_check.skip_ws();
    if syntax_check.pos != syntax_check.bytes.len() {
        return Err(JOURNAL_ERR_INVALID_JSON);
    }
    Ok(())
}

fn read_journal_entries(json: &str) -> Result<Vec<JournalEntry>, i32> {
    let mut parser = JsonParser::new(json);
    open_journal_array(&mut parser)?;
    let mut entries: Vec<JournalEntry> = Vec::new();
    let mut seen_paths: HashSet<String> = HashSet::new();
    loop {
        let entry = parse_entry(&mut parser)?;
        register_entry(&mut entries, &mut seen_paths, entry)?;
        if !next_entry_separator(&mut parser)? {
            break;
        }
    }
    Ok(entries)
}

/// Consumes `[` and refuses the empty array, which has no valid rendering.
fn open_journal_array(parser: &mut JsonParser<'_>) -> Result<(), i32> {
    parser.skip_ws();
    if parser.peek() != Some(b'[') {
        return Err(JOURNAL_ERR_INVALID_COUNT);
    }
    parser.pos += 1;
    parser.skip_ws();
    if parser.peek() == Some(b']') {
        return Err(JOURNAL_ERR_INVALID_COUNT);
    }
    Ok(())
}

fn parse_entry(parser: &mut JsonParser<'_>) -> Result<JournalEntry, i32> {
    parser.skip_ws();
    if parser.peek() != Some(b'{') {
        return Err(JOURNAL_ERR_ENTRY_NOT_OBJECT);
    }
    parser.pos += 1;
    parser.skip_ws();
    let fields = read_entry_fields(parser)?;
    parser.expect_byte(b'}')?;
    fields.finish()
}

fn read_entry_fields(parser: &mut JsonParser<'_>) -> Result<EntryFields, i32> {
    let mut fields = EntryFields::default();
    if parser.peek() == Some(b'}') {
        return Ok(fields);
    }
    loop {
        parser.skip_ws();
        let key = parser.parse_string()?;
        parser.skip_ws();
        parser.expect_byte(b':')?;
        let val = parser.parse_scalar_or_skip(2)?;
        fields.accept(&key, val)?;

        parser.skip_ws();
        match parser.peek() {
            Some(b',') => parser.pos += 1,
            Some(b'}') => break,
            _ => return Err(JOURNAL_ERR_INVALID_JSON),
        }
    }
    Ok(fields)
}

/// One entry's fields, each tracked so a repeat or an unknown key is refused.
#[derive(Default)]
struct EntryFields {
    path: Option<String>,
    existed: Option<bool>,
    value: Option<i32>,
    seen_path: bool,
    seen_existed: bool,
    seen_value: bool,
}

impl EntryFields {
    fn accept(&mut self, key: &str, val: JsonValue) -> Result<(), i32> {
        match key {
            "Path" => {
                mark_seen(&mut self.seen_path)?;
                if let JsonValue::String(s) = val {
                    self.path = Some(s);
                }
            }
            "Existed" => {
                mark_seen(&mut self.seen_existed)?;
                if let JsonValue::Bool(b) = val {
                    self.existed = Some(b);
                }
            }
            "Value" => {
                mark_seen(&mut self.seen_value)?;
                if let JsonValue::Int32(n) = val {
                    self.value = Some(n);
                }
            }
            _ => return Err(JOURNAL_ERR_DUPLICATE_OR_UNEXPECTED_FIELD),
        }
        Ok(())
    }

    fn finish(self) -> Result<JournalEntry, i32> {
        let (Some(path), Some(existed), Some(value)) = (self.path, self.existed, self.value) else {
            return Err(JOURNAL_ERR_MISSING_OR_INVALID_FIELD);
        };
        if !existed && value != 0 {
            return Err(JOURNAL_ERR_INCONSISTENT_MISSING_ORIGINAL);
        }
        Ok(JournalEntry {
            path,
            existed,
            value,
        })
    }
}

fn mark_seen(seen: &mut bool) -> Result<(), i32> {
    if *seen {
        return Err(JOURNAL_ERR_DUPLICATE_OR_UNEXPECTED_FIELD);
    }
    *seen = true;
    Ok(())
}

/// Keeps one trusted endpoint per path, case-insensitively, up to the cap.
fn register_entry(
    entries: &mut Vec<JournalEntry>,
    seen_paths: &mut HashSet<String>,
    entry: JournalEntry,
) -> Result<(), i32> {
    if !is_trusted_endpoint_path(&entry.path) {
        return Err(JOURNAL_ERR_UNSAFE_OR_DUPLICATE_ENDPOINT);
    }
    if !seen_paths.insert(entry.path.to_ascii_lowercase()) {
        return Err(JOURNAL_ERR_UNSAFE_OR_DUPLICATE_ENDPOINT);
    }
    entries.push(entry);
    if entries.len() > MAX_JOURNAL_ENTRIES {
        return Err(JOURNAL_ERR_INVALID_COUNT);
    }
    Ok(())
}

/// Answers `true` for a comma between entries, `false` for the closing bracket.
fn next_entry_separator(parser: &mut JsonParser<'_>) -> Result<bool, i32> {
    parser.skip_ws();
    match parser.peek() {
        Some(b',') => {
            parser.pos += 1;
            Ok(true)
        }
        Some(b']') => Ok(false),
        _ => Err(JOURNAL_ERR_INVALID_JSON),
    }
}

pub(super) fn render_journal(entries: &[JournalEntry]) -> String {
    let mut out = String::with_capacity(entries.len() * 128);
    for entry in entries {
        let existed_digit = if entry.existed { '1' } else { '0' };
        let _ = writeln!(out, "{}\t{}\t{}", entry.path, existed_digit, entry.value);
    }
    out
}
