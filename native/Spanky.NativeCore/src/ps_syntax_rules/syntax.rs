//! Lexical and structural pre-validation of a PowerShell 7 script without
//! evaluating it, and its FFI entry point.

use std::panic::{catch_unwind, AssertUnwindSafe};

use super::buffer::write_utf8_buffer;
use super::delimiters::{
    is_bareword_byte, is_comment_boundary, is_quote_boundary, match_here_string_header,
    DelimiterKind, MAX_DELIMITER_DEPTH,
};
use super::{
    PS_SYNTAX_ERR_INVALID_UTF8, PS_SYNTAX_ERR_OVERSIZED, PS_SYNTAX_ERR_UNCLOSED_DELIMITER,
    PS_SYNTAX_ERR_UNMATCHED_CLOSER, PS_SYNTAX_ERR_UNTERMINATED_BLOCK_COMMENT,
    PS_SYNTAX_ERR_UNTERMINATED_HERE_STRING, PS_SYNTAX_ERR_UNTERMINATED_STRING,
    PS_SYNTAX_ERR_UNTERMINATED_VARIABLE, PS_SYNTAX_OK,
};

const MAX_SCRIPT_BYTES: usize = 4 * 1024 * 1024;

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
            return write_utf8_buffer(
                "Script exceeds maximum syntax check size.",
                out_error_buf,
                out_error_cap,
            );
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

#[cfg(test)]
mod tests;
