//! Pure PowerShell 7 lexical tokenization, structural syntax pre-validation,
//! `pwsh` parser output classification, and `PATH` candidate normalization for
//! `PowerShellSyntaxService`.

use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::net_semantics::is_cs_whitespace;
use crate::{bounded_utf16_or_empty, SEPARATOR};

const MAX_SCRIPT_BYTES: usize = 4 * 1024 * 1024;
const MAX_OUTPUT_BYTES: usize = 2 * 1024 * 1024;
const MAX_PATH_ENV_UNITS: usize = 65_536;
const MAX_FILENAME_UNITS: usize = 512;
const MAX_DELIMITER_DEPTH: usize = 1_024;

pub(crate) const PS_SYNTAX_OK: i32 = 0;
pub(crate) const PS_SYNTAX_ERR_UNTERMINATED_STRING: i32 = 1;
pub(crate) const PS_SYNTAX_ERR_UNTERMINATED_HERE_STRING: i32 = 2;
pub(crate) const PS_SYNTAX_ERR_UNTERMINATED_BLOCK_COMMENT: i32 = 3;
pub(crate) const PS_SYNTAX_ERR_UNMATCHED_CLOSER: i32 = 4;
pub(crate) const PS_SYNTAX_ERR_UNCLOSED_DELIMITER: i32 = 5;
pub(crate) const PS_SYNTAX_ERR_UNTERMINATED_VARIABLE: i32 = 6;
pub(crate) const PS_SYNTAX_ERR_INVALID_UTF8: i32 = 7;
pub(crate) const PS_SYNTAX_ERR_OVERSIZED: i32 = 8;

pub(crate) const PS_PWSH_PARSE_OK: i32 = 0;
pub(crate) const PS_PWSH_PARSE_PROCESS_FAILED: i32 = 1;
pub(crate) const PS_PWSH_PARSE_SYNTAX_INVALID: i32 = 2;

const PWSH_PARSE_OK_MARKER: &str = "SPANKY_PARSE_OK";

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

fn parse_flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn trim_cs_whitespace(text: &str) -> &str {
    text.trim_matches(is_cs_whitespace)
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum DelimiterKind {
    Paren,
    Brace,
    Bracket,
    /// `$( ... )` subexpression nested inside a double-quoted string.
    SubExprInDoubleQuote,
}

impl DelimiterKind {
    fn expected_closer(self) -> char {
        match self {
            Self::Paren | Self::SubExprInDoubleQuote => ')',
            Self::Brace => '}',
            Self::Bracket => ']',
        }
    }

    fn opener_char(self) -> char {
        match self {
            Self::Paren | Self::SubExprInDoubleQuote => '(',
            Self::Brace => '{',
            Self::Bracket => '[',
        }
    }
}

struct SyntaxResult {
    status: i32,
    line: u32,
    token_count: u32,
    error_message: String,
}

impl SyntaxResult {
    fn ok(token_count: u32) -> Self {
        Self {
            status: PS_SYNTAX_OK,
            line: 0,
            token_count,
            error_message: String::new(),
        }
    }

    fn err(status: i32, line: u32, token_count: u32, error_message: String) -> Self {
        Self {
            status,
            line,
            token_count,
            error_message,
        }
    }
}

fn is_quote_boundary(prev: Option<u8>) -> bool {
    match prev {
        None => true,
        Some(b) => matches!(
            b,
            b' ' | b'\t'
                | b'\r'
                | b'\n'
                | b'('
                | b'{'
                | b'['
                | b','
                | b';'
                | b'='
                | b'|'
                | b'&'
                | b':'
                | b'+'
                | b'-'
                | b'*'
                | b'/'
                | b'%'
                | b'!'
                | b'?'
                | b'@'
                | b'>'
                | b'<'
        ),
    }
}

fn is_comment_boundary(prev: Option<u8>) -> bool {
    match prev {
        None => true,
        Some(b) => matches!(
            b,
            b' ' | b'\t' | b'\r' | b'\n' | b';' | b'(' | b')' | b'{' | b'}' | b'[' | b']' | b'|' | b',' | b'&'
        ),
    }
}

fn is_bareword_byte(b: u8) -> bool {
    !matches!(
        b,
        b' ' | b'\t'
            | b'\r'
            | b'\n'
            | b'('
            | b')'
            | b'{'
            | b'}'
            | b'['
            | b']'
            | b';'
            | b'|'
            | b','
            | b'&'
            | b'#'
            | b'`'
            | b'\''
            | b'"'
            | b'$'
    )
}

/// Checks if `bytes[pos..]` starts a here-string header (`@'` or `@"` followed by
/// optional spaces/tabs and a newline). Returns the index immediately after the newline.
fn match_here_string_header(bytes: &[u8], pos: usize) -> Option<(u8, usize)> {
    if pos + 2 > bytes.len() || bytes[pos] != b'@' {
        return None;
    }
    let quote = bytes[pos + 1];
    if quote != b'\'' && quote != b'"' {
        return None;
    }
    let mut i = pos + 2;
    while i < bytes.len() && matches!(bytes[i], b' ' | b'\t') {
        i += 1;
    }
    if i < bytes.len() && bytes[i] == b'\r' {
        if i + 1 < bytes.len() && bytes[i + 1] == b'\n' {
            return Some((quote, i + 2));
        }
        return Some((quote, i + 1));
    }
    if i < bytes.len() && bytes[i] == b'\n' {
        return Some((quote, i + 1));
    }
    None
}

/// Scans a PowerShell UTF-8 script for lexical and structural syntax errors without evaluating it.
fn validate_ps_syntax(script: &str) -> SyntaxResult {
    let script = script.strip_prefix('\u{feff}').unwrap_or(script);
    let bytes = script.as_bytes();
    let len = bytes.len();

    let mut i = 0usize;
    let mut line = 1u32;
    let mut token_count = 0u32;
    let mut stack: Vec<(DelimiterKind, u32)> = Vec::new();
    // Tracks whether we are currently inside a double-quoted string (with its opening line).
    let mut in_double_quote: Option<u32> = None;
    // Saved double-quote opening lines for nested `$( ... )` subexpressions.
    let mut saved_double_quotes: Vec<u32> = Vec::new();

    while i < len {
        if let Some(open_line) = in_double_quote {
            let b = bytes[i];
            match b {
                b'`' => {
                    // Backtick escapes the next byte/char (including `"`, `$`, `` ` ``, or newline).
                    i += 1;
                    if i < len {
                        if bytes[i] == b'\r' {
                            line = line.saturating_add(1);
                            if i + 1 < len && bytes[i + 1] == b'\n' {
                                i += 2;
                            } else {
                                i += 1;
                            }
                        } else if bytes[i] == b'\n' {
                            line = line.saturating_add(1);
                            i += 1;
                        } else {
                            i += 1;
                        }
                    }
                }
                b'"' => {
                    if i + 1 < len && bytes[i + 1] == b'"' {
                        // Doubled quote inside double-quoted string is an escaped literal quote.
                        i += 2;
                    } else {
                        in_double_quote = None;
                        i += 1;
                    }
                }
                b'$' if i + 1 < len && bytes[i + 1] == b'(' => {
                    if stack.len() >= MAX_DELIMITER_DEPTH {
                        return SyntaxResult::err(
                            PS_SYNTAX_ERR_UNCLOSED_DELIMITER,
                            line,
                            token_count,
                            format!("Maximum nesting depth exceeded at line {line}."),
                        );
                    }
                    saved_double_quotes.push(open_line);
                    in_double_quote = None;
                    stack.push((DelimiterKind::SubExprInDoubleQuote, line));
                    token_count = token_count.saturating_add(1);
                    i += 2;
                }
                b'\r' => {
                    line = line.saturating_add(1);
                    if i + 1 < len && bytes[i + 1] == b'\n' {
                        i += 2;
                    } else {
                        i += 1;
                    }
                }
                b'\n' => {
                    line = line.saturating_add(1);
                    i += 1;
                }
                _ => {
                    i += 1;
                }
            }
            continue;
        }

        let b = bytes[i];
        let prev = if i > 0 { Some(bytes[i - 1]) } else { None };

        // Newlines
        if b == b'\r' {
            line = line.saturating_add(1);
            if i + 1 < len && bytes[i + 1] == b'\n' {
                i += 2;
            } else {
                i += 1;
            }
            continue;
        }
        if b == b'\n' {
            line = line.saturating_add(1);
            i += 1;
            continue;
        }
        if b == b' ' || b == b'\t' {
            i += 1;
            continue;
        }

        // Backtick escape outside strings
        if b == b'`' {
            i += 1;
            if i < len {
                if bytes[i] == b'\r' {
                    line = line.saturating_add(1);
                    if i + 1 < len && bytes[i + 1] == b'\n' {
                        i += 2;
                    } else {
                        i += 1;
                    }
                } else if bytes[i] == b'\n' {
                    line = line.saturating_add(1);
                    i += 1;
                } else {
                    i += 1;
                }
            }
            continue;
        }

        // Block comment <# ... #>
        if b == b'<' && i + 1 < len && bytes[i + 1] == b'#' {
            let start_line = line;
            token_count = token_count.saturating_add(1);
            i += 2;
            let mut closed = false;
            while i < len {
                if bytes[i] == b'#' && i + 1 < len && bytes[i + 1] == b'>' {
                    i += 2;
                    closed = true;
                    break;
                }
                if bytes[i] == b'\r' {
                    line = line.saturating_add(1);
                    if i + 1 < len && bytes[i + 1] == b'\n' {
                        i += 2;
                    } else {
                        i += 1;
                    }
                } else if bytes[i] == b'\n' {
                    line = line.saturating_add(1);
                    i += 1;
                } else {
                    i += 1;
                }
            }
            if !closed {
                return SyntaxResult::err(
                    PS_SYNTAX_ERR_UNTERMINATED_BLOCK_COMMENT,
                    start_line,
                    token_count,
                    format!("Unterminated block comment starting at line {start_line}."),
                );
            }
            continue;
        }

        // Single-line comment # ... (at token boundary)
        if b == b'#' && is_comment_boundary(prev) {
            token_count = token_count.saturating_add(1);
            i += 1;
            while i < len && bytes[i] != b'\n' && bytes[i] != b'\r' {
                i += 1;
            }
            continue;
        }

        // Here-strings @' ... '@ or @" ... "@
        if b == b'@' {
            if let Some((quote, body_start)) = match_here_string_header(bytes, i) {
                let start_line = line;
                token_count = token_count.saturating_add(1);
                line = line.saturating_add(1);
                i = body_start;
                let mut closed = false;
                while i < len {
                    // Terminator must appear at column 0 (start of line).
                    if bytes[i] == quote && i + 1 < len && bytes[i + 1] == b'@' {
                        i += 2;
                        closed = true;
                        break;
                    }
                    // Advance to next line.
                    while i < len && bytes[i] != b'\n' && bytes[i] != b'\r' {
                        i += 1;
                    }
                    if i < len {
                        line = line.saturating_add(1);
                        if bytes[i] == b'\r' && i + 1 < len && bytes[i + 1] == b'\n' {
                            i += 2;
                        } else {
                            i += 1;
                        }
                    }
                }
                if !closed {
                    return SyntaxResult::err(
                        PS_SYNTAX_ERR_UNTERMINATED_HERE_STRING,
                        start_line,
                        token_count,
                        format!("Unterminated here-string starting at line {start_line}."),
                    );
                }
                continue;
            }
        }

        // Single-quoted string '...' (at token boundary)
        if b == b'\'' && is_quote_boundary(prev) {
            let start_line = line;
            token_count = token_count.saturating_add(1);
            i += 1;
            let mut closed = false;
            while i < len {
                if bytes[i] == b'\'' {
                    if i + 1 < len && bytes[i + 1] == b'\'' {
                        i += 2;
                        continue;
                    }
                    i += 1;
                    closed = true;
                    break;
                }
                if bytes[i] == b'\r' {
                    line = line.saturating_add(1);
                    if i + 1 < len && bytes[i + 1] == b'\n' {
                        i += 2;
                    } else {
                        i += 1;
                    }
                } else if bytes[i] == b'\n' {
                    line = line.saturating_add(1);
                    i += 1;
                } else {
                    i += 1;
                }
            }
            if !closed {
                return SyntaxResult::err(
                    PS_SYNTAX_ERR_UNTERMINATED_STRING,
                    start_line,
                    token_count,
                    format!("Unterminated single-quoted string starting at line {start_line}."),
                );
            }
            continue;
        }

        // Double-quoted string "..." (at token boundary)
        if b == b'"' && is_quote_boundary(prev) {
            token_count = token_count.saturating_add(1);
            in_double_quote = Some(line);
            i += 1;
            continue;
        }

        // Braced variable ${...}
        if b == b'$' && i + 1 < len && bytes[i + 1] == b'{' {
            let start_line = line;
            token_count = token_count.saturating_add(1);
            i += 2;
            let mut closed = false;
            while i < len {
                if bytes[i] == b'`' {
                    i += 1;
                    if i < len {
                        if bytes[i] == b'\n' {
                            line = line.saturating_add(1);
                        }
                        i += 1;
                    }
                    continue;
                }
                if bytes[i] == b'}' {
                    i += 1;
                    closed = true;
                    break;
                }
                if bytes[i] == b'\r' {
                    line = line.saturating_add(1);
                    if i + 1 < len && bytes[i + 1] == b'\n' {
                        i += 2;
                    } else {
                        i += 1;
                    }
                } else if bytes[i] == b'\n' {
                    line = line.saturating_add(1);
                    i += 1;
                } else {
                    i += 1;
                }
            }
            if !closed {
                return SyntaxResult::err(
                    PS_SYNTAX_ERR_UNTERMINATED_VARIABLE,
                    start_line,
                    token_count,
                    format!("Unterminated braced variable starting at line {start_line}."),
                );
            }
            continue;
        }

        // Delimiter openers
        if matches!(b, b'(' | b'{' | b'[') {
            if stack.len() >= MAX_DELIMITER_DEPTH {
                return SyntaxResult::err(
                    PS_SYNTAX_ERR_UNCLOSED_DELIMITER,
                    line,
                    token_count,
                    format!("Maximum nesting depth exceeded at line {line}."),
                );
            }
            let kind = match b {
                b'(' => DelimiterKind::Paren,
                b'{' => DelimiterKind::Brace,
                _ => DelimiterKind::Bracket,
            };
            stack.push((kind, line));
            token_count = token_count.saturating_add(1);
            i += 1;
            continue;
        }

        // Delimiter closers
        if matches!(b, b')' | b'}' | b']') {
            let closer = b as char;
            token_count = token_count.saturating_add(1);
            let Some((top, _open_line)) = stack.pop() else {
                return SyntaxResult::err(
                    PS_SYNTAX_ERR_UNMATCHED_CLOSER,
                    line,
                    token_count,
                    format!("Unexpected closing token '{closer}' at line {line}."),
                );
            };
            if top.expected_closer() != closer {
                return SyntaxResult::err(
                    PS_SYNTAX_ERR_UNMATCHED_CLOSER,
                    line,
                    token_count,
                    format!(
                        "Mismatched closing token '{closer}' at line {line}; expected '{}'.",
                        top.expected_closer()
                    ),
                );
            }
            if top == DelimiterKind::SubExprInDoubleQuote {
                in_double_quote = saved_double_quotes.pop();
            }
            i += 1;
            continue;
        }

        // Regular token (word/operator/variable)
        token_count = token_count.saturating_add(1);
        i += 1;
        if is_bareword_byte(b) {
            while i < len && is_bareword_byte(bytes[i]) {
                i += 1;
            }
        }
    }

    if let Some(open_line) = in_double_quote {
        return SyntaxResult::err(
            PS_SYNTAX_ERR_UNTERMINATED_STRING,
            open_line,
            token_count,
            format!("Unterminated double-quoted string starting at line {open_line}."),
        );
    }

    if let Some((kind, open_line)) = stack.last().copied() {
        return SyntaxResult::err(
            PS_SYNTAX_ERR_UNCLOSED_DELIMITER,
            open_line,
            token_count,
            format!(
                "Missing closing '{}' for '{}' opened at line {open_line}.",
                kind.expected_closer(),
                kind.opener_char()
            ),
        );
    }

    SyntaxResult::ok(token_count)
}

fn classify_pwsh_parse_output(success: bool, stdout: &str, stderr: &str) -> (i32, String) {
    if !success {
        return (
            PS_PWSH_PARSE_PROCESS_FAILED,
            format!("PowerShell 7 parser failed: {}", trim_cs_whitespace(stderr)),
        );
    }
    let trimmed = trim_cs_whitespace(stdout);
    if trimmed == PWSH_PARSE_OK_MARKER {
        (PS_PWSH_PARSE_OK, String::new())
    } else {
        (
            PS_PWSH_PARSE_SYNTAX_INVALID,
            format!("PowerShell script syntax invalid: {trimmed}"),
        )
    }
}

fn has_invalid_windows_path_chars(segment: &str) -> bool {
    segment
        .chars()
        .any(|c| (c as u32) < 0x20 || matches!(c, '<' | '>' | '|' | '"'))
}

fn extract_path_candidates(path_env: &str, file_name: &str) -> String {
    if trim_cs_whitespace(path_env).is_empty() || trim_cs_whitespace(file_name).is_empty() {
        return String::new();
    }
    if has_invalid_windows_path_chars(file_name) {
        return String::new();
    }
    let mut output = String::new();
    for raw_dir in path_env.split(';') {
        if raw_dir.is_empty() {
            continue;
        }
        let trimmed = trim_cs_whitespace(raw_dir).trim_matches('"');
        if trimmed.is_empty() || has_invalid_windows_path_chars(trimmed) {
            continue;
        }
        if !output.is_empty() {
            output.push('\n');
        }
        output.push_str(trimmed);
        if !trimmed.ends_with(SEPARATOR) && !trimmed.ends_with('/') {
            output.push(SEPARATOR);
        }
        output.push_str(file_name);
    }
    output
}

/// Validates PowerShell 7 script lexical/structural syntax from UTF-8 bytes without evaluation.
///
/// Writes `out_status` (`0` = OK, `> 0` = syntax error code), `out_line` (1-based error line
/// or `0`), and `out_token_count`. When `out_status > 0`, writes a NUL-terminated UTF-8 error
/// message into `out_error_buf` (returning `<= -2` if `out_error_cap` is insufficient).
/// Returns `-1` on invalid FFI arguments or panic.
///
/// # Safety
/// `out_status`, `out_line`, and `out_token_count` must be non-null and aligned.
/// When `script_len > 0`, `script_utf8` must be valid for `script_len` bytes.
/// When `out_error_buf` is non-null, it must be writable for `out_error_cap` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_ps_validate_syntax_utf8(
    script_utf8: *const u8,
    script_len: usize,
    out_error_buf: *mut u8,
    out_error_cap: usize,
    out_status: *mut i32,
    out_line: *mut u32,
    out_token_count: *mut u32,
) -> isize {
    catch_unwind(AssertUnwindSafe(|| {
        if out_status.is_null()
            || !out_status.is_aligned()
            || out_line.is_null()
            || !out_line.is_aligned()
            || out_token_count.is_null()
            || !out_token_count.is_aligned()
        {
            return -1;
        }
        *out_status = PS_SYNTAX_OK;
        *out_line = 0;
        *out_token_count = 0;

        if script_len > MAX_SCRIPT_BYTES {
            *out_status = PS_SYNTAX_ERR_OVERSIZED;
            return write_utf8_buffer("Script exceeds maximum syntax check size.", out_error_buf, out_error_cap);
        }
        let slice = if script_len == 0 {
            &[]
        } else if script_utf8.is_null() {
            return -1;
        } else {
            std::slice::from_raw_parts(script_utf8, script_len)
        };

        let Ok(script) = std::str::from_utf8(slice) else {
            *out_status = PS_SYNTAX_ERR_INVALID_UTF8;
            return write_utf8_buffer("Script is not valid UTF-8.", out_error_buf, out_error_cap);
        };

        let result = validate_ps_syntax(script);
        *out_status = result.status;
        *out_line = result.line;
        *out_token_count = result.token_count;

        if result.status == PS_SYNTAX_OK {
            if !out_error_buf.is_null() && out_error_cap > 0 {
                *out_error_buf = 0;
            }
            0
        } else {
            write_utf8_buffer(&result.error_message, out_error_buf, out_error_cap)
        }
    }))
    .unwrap_or(-1)
}

/// Classifies `pwsh.exe` parse process output into OK / process-failed / syntax-invalid.
///
/// Writes `out_status` (`0` = OK, `1` = process failed, `2` = syntax invalid) and any error
/// message into `out_msg_buf`. Returns `>= 0` bytes written, `<= -2` for required capacity,
/// or `-1` on invalid FFI arguments or panic.
///
/// # Safety
/// `out_status` must be non-null and aligned. Input slices must be valid for their lengths
/// when non-zero; `out_msg_buf` must be writable for `out_msg_cap` bytes when non-null.
#[no_mangle]
pub unsafe extern "C" fn spanky_ps_classify_pwsh_parse_output_utf8(
    success: u8,
    stdout_utf8: *const u8,
    stdout_len: usize,
    stderr_utf8: *const u8,
    stderr_len: usize,
    out_msg_buf: *mut u8,
    out_msg_cap: usize,
    out_status: *mut i32,
) -> isize {
    catch_unwind(AssertUnwindSafe(|| {
        if out_status.is_null() || !out_status.is_aligned() {
            return -1;
        }
        let Some(success) = parse_flag(success) else {
            return -1;
        };
        if stdout_len > MAX_OUTPUT_BYTES || stderr_len > MAX_OUTPUT_BYTES {
            return -1;
        }
        let stdout_slice = if stdout_len == 0 {
            &[]
        } else if stdout_utf8.is_null() {
            return -1;
        } else {
            std::slice::from_raw_parts(stdout_utf8, stdout_len)
        };
        let stderr_slice = if stderr_len == 0 {
            &[]
        } else if stderr_utf8.is_null() {
            return -1;
        } else {
            std::slice::from_raw_parts(stderr_utf8, stderr_len)
        };
        let Ok(stdout) = std::str::from_utf8(stdout_slice) else {
            return -1;
        };
        let Ok(stderr) = std::str::from_utf8(stderr_slice) else {
            return -1;
        };

        let (status, message) = classify_pwsh_parse_output(success, stdout, stderr);
        *out_status = status;
        if status == PS_PWSH_PARSE_OK {
            if !out_msg_buf.is_null() && out_msg_cap > 0 {
                *out_msg_buf = 0;
            }
            0
        } else {
            write_utf8_buffer(&message, out_msg_buf, out_msg_cap)
        }
    }))
    .unwrap_or(-1)
}

/// Normalizes a Windows `PATH` environment string and emits `\n`-delimited candidate file paths.
///
/// Returns `>= 0` bytes written, `<= -2` for required buffer capacity, or `-1` on invalid input.
///
/// # Safety
/// `path_env` and `file_name` must each be null or a valid NUL-terminated UTF-16 string.
/// When `out_buf` is non-null, it must be writable for `out_cap` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_ps_extract_path_candidates_utf8(
    path_env: *const u16,
    file_name: *const u16,
    out_buf: *mut u8,
    out_cap: usize,
) -> isize {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(path_str) = bounded_utf16_or_empty(path_env, MAX_PATH_ENV_UNITS) else {
            return -1;
        };
        let Some(file_str) = bounded_utf16_or_empty(file_name, MAX_FILENAME_UNITS) else {
            return -1;
        };
        let candidates = extract_path_candidates(&path_str, &file_str);
        write_utf8_buffer(&candidates, out_buf, out_cap)
    }))
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn utf16z(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    fn run_validate(script: &str) -> (i32, u32, u32, String) {
        let bytes = script.as_bytes();
        let mut buf = vec![0u8; 256];
        let mut status = -1;
        let mut line = 0;
        let mut tokens = 0;
        let written = unsafe {
            spanky_ps_validate_syntax_utf8(
                bytes.as_ptr(),
                bytes.len(),
                buf.as_mut_ptr(),
                buf.len(),
                &mut status,
                &mut line,
                &mut tokens,
            )
        };
        assert!(written >= 0, "unexpected FFI return {written}");
        let msg = String::from_utf8_lossy(&buf[..written as usize]).into_owned();
        (status, line, tokens, msg)
    }

    #[test]
    fn valid_powershell_constructs_pass_lexical_validation() {
        let script = "\u{feff}<# block comment\nwith (unmatched [stuff \"inside\"\n#>\n\
            # line comment with 'unclosed quote\n\
            $name = \"Hello $(Get-Date -Format 'yyyy-MM-dd') `\"world`\"\"\n\
            $single = 'it''s fine [not a bracket]'\n\
            $braced = ${env:ProgramFiles(x86)}\n\
            $url = https://example.com/#anchor\n\
            Write-Host don't panic\n\
            $here = @'\n\
            unclosed \"quotes\" and {braces}\n\
            '@\n\
            $here2 = @\"\n\
            hello $(1 + 2)\n\
            \"@\n\
            if ($true) { $arr = @(1, 2, 3); $h = @{ a = [int[]]@(1) } }\n";

        let (status, line, tokens, msg) = run_validate(script);
        assert_eq!(status, PS_SYNTAX_OK, "unexpected error: {msg}");
        assert_eq!(line, 0);
        assert!(tokens > 20);
    }

    #[test]
    fn detects_unterminated_strings_comments_and_here_strings() {
        let (status, line, _, _) = run_validate("$x = 'hello\nworld");
        assert_eq!(status, PS_SYNTAX_ERR_UNTERMINATED_STRING);
        assert_eq!(line, 1);

        let (status, line, _, _) = run_validate("$x = \"hello\nworld");
        assert_eq!(status, PS_SYNTAX_ERR_UNTERMINATED_STRING);
        assert_eq!(line, 1);

        let (status, line, _, _) = run_validate("<# comment\nstill open");
        assert_eq!(status, PS_SYNTAX_ERR_UNTERMINATED_BLOCK_COMMENT);
        assert_eq!(line, 1);

        let (status, line, _, _) = run_validate("$x = @'\nline1\n  '@\n");
        assert_eq!(status, PS_SYNTAX_ERR_UNTERMINATED_HERE_STRING);
        assert_eq!(line, 1);

        let (status, line, _, _) = run_validate("$x = ${unterminated");
        assert_eq!(status, PS_SYNTAX_ERR_UNTERMINATED_VARIABLE);
        assert_eq!(line, 1);
    }

    #[test]
    fn detects_mismatched_and_unclosed_delimiters() {
        let (status, line, _, _) = run_validate("if ($true) {\n  $x = (1 + 2]\n}");
        assert_eq!(status, PS_SYNTAX_ERR_UNMATCHED_CLOSER);
        assert_eq!(line, 2);

        let (status, line, _, _) = run_validate("function Foo {\n  Write-Host 'hi'\n");
        assert_eq!(status, PS_SYNTAX_ERR_UNCLOSED_DELIMITER);
        assert_eq!(line, 1);

        let (status, line, _, _) = run_validate("Write-Host 'ok')\n");
        assert_eq!(status, PS_SYNTAX_ERR_UNMATCHED_CLOSER);
        assert_eq!(line, 1);

        // Nested subexpression inside double-quoted string with mismatched bracket.
        let (status, line, _, _) = run_validate("$s = \"val=$(1 + [2)\"");
        assert_eq!(status, PS_SYNTAX_ERR_UNMATCHED_CLOSER);
        assert_eq!(line, 1);
    }

    #[test]
    fn classifies_pwsh_parse_output_and_extracts_path_candidates() {
        let mut buf = vec![0u8; 256];
        let mut status = -1;

        let ok_out = b"  SPANKY_PARSE_OK\r\n";
        let written = unsafe {
            spanky_ps_classify_pwsh_parse_output_utf8(
                1,
                ok_out.as_ptr(),
                ok_out.len(),
                std::ptr::null(),
                0,
                buf.as_mut_ptr(),
                buf.len(),
                &mut status,
            )
        };
        assert_eq!(written, 0);
        assert_eq!(status, PS_PWSH_PARSE_OK);

        let err_out = b"Missing closing '}' in statement block.\n";
        let written = unsafe {
            spanky_ps_classify_pwsh_parse_output_utf8(
                1,
                err_out.as_ptr(),
                err_out.len(),
                std::ptr::null(),
                0,
                buf.as_mut_ptr(),
                buf.len(),
                &mut status,
            )
        };
        assert!(written > 0);
        assert_eq!(status, PS_PWSH_PARSE_SYNTAX_INVALID);
        let msg = String::from_utf8_lossy(&buf[..written as usize]);
        assert_eq!(
            msg,
            "PowerShell script syntax invalid: Missing closing '}' in statement block."
        );

        let stderr = b"pwsh crashed\n";
        let written = unsafe {
            spanky_ps_classify_pwsh_parse_output_utf8(
                0,
                std::ptr::null(),
                0,
                stderr.as_ptr(),
                stderr.len(),
                buf.as_mut_ptr(),
                buf.len(),
                &mut status,
            )
        };
        assert!(written > 0);
        assert_eq!(status, PS_PWSH_PARSE_PROCESS_FAILED);
        let msg = String::from_utf8_lossy(&buf[..written as usize]);
        assert_eq!(msg, "PowerShell 7 parser failed: pwsh crashed");

        let path_env = utf16z("  \"C:\\Program Files\\PowerShell\\7\" ; ; C:\\Bad|Dir ; C:\\Tools\\  ");
        let file_name = utf16z("pwsh.exe");
        let written = unsafe {
            spanky_ps_extract_path_candidates_utf8(
                path_env.as_ptr(),
                file_name.as_ptr(),
                buf.as_mut_ptr(),
                buf.len(),
            )
        };
        assert!(written > 0);
        let joined = String::from_utf8_lossy(&buf[..written as usize]);
        assert_eq!(
            joined,
            "C:\\Program Files\\PowerShell\\7\\pwsh.exe\nC:\\Tools\\pwsh.exe"
        );
    }
}
