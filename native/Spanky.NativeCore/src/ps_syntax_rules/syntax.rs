use super::buffer::write_utf8_buffer;
use super::delimiters::{
    is_bareword_byte, is_comment_boundary, is_quote_boundary, match_here_string_header,
    DelimiterKind,
};
use super::*;

pub(super) struct SyntaxResult {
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
    let mut scanner = Scanner::new(script);
    while scanner.i < scanner.len {
        if let Some(error) = scanner.step() {
            return error;
        }
    }
    scanner.finish()
}

// One pass over the bytes, one job per method. Every helper leaves the cursor on
// the next unconsumed byte and reports a syntax error instead of recovering.
struct Scanner<'a> {
    bytes: &'a [u8],
    len: usize,
    i: usize,
    line: u32,
    token_count: u32,
    stack: Vec<(DelimiterKind, u32)>,
    // Line of the double-quoted string we are inside, if any.
    in_double_quote: Option<u32>,
    // Opening lines saved while a `$( ... )` subexpression runs inside a string.
    saved_double_quotes: Vec<u32>,
}

impl<'a> Scanner<'a> {
    fn new(script: &'a str) -> Self {
        let script = script.strip_prefix('\u{feff}').unwrap_or(script);
        let bytes = script.as_bytes();
        Self {
            bytes,
            len: bytes.len(),
            i: 0,
            line: 1,
            token_count: 0,
            stack: Vec::new(),
            in_double_quote: None,
            saved_double_quotes: Vec::new(),
        }
    }

    fn step(&mut self) -> Option<SyntaxResult> {
        if self.in_double_quote.is_some() {
            return self.double_quote_body();
        }
        if self.skip_trivia() {
            return None;
        }
        if let Some(result) = self.comment() {
            return result;
        }
        if let Some(result) = self.quoted_or_variable() {
            return result;
        }
        if let Some(result) = self.delimiter() {
            return result;
        }
        self.regular_token();
        None
    }

    fn byte(&self) -> u8 {
        self.bytes[self.i]
    }

    fn previous(&self) -> Option<u8> {
        if self.i > 0 {
            Some(self.bytes[self.i - 1])
        } else {
            None
        }
    }

    fn next_is(&self, byte: u8) -> bool {
        self.i + 1 < self.len && self.bytes[self.i + 1] == byte
    }

    fn token(&mut self) {
        self.token_count = self.token_count.saturating_add(1);
    }

    fn failure(&self, status: i32, line: u32, message: String) -> Option<SyntaxResult> {
        Some(SyntaxResult::err(status, line, self.token_count, message))
    }

    fn depth_exceeded(&self) -> Option<SyntaxResult> {
        if self.stack.len() < MAX_DELIMITER_DEPTH {
            return None;
        }
        self.failure(
            PS_SYNTAX_ERR_UNCLOSED_DELIMITER,
            self.line,
            format!("Maximum nesting depth exceeded at line {}.", self.line),
        )
    }

    // Consumes CRLF, CR or LF and counts one line.
    fn newline(&mut self) {
        let wide = self.byte() == b'\r' && self.next_is(b'\n');
        self.line = self.line.saturating_add(1);
        self.i += if wide { 2 } else { 1 };
    }

    // A backtick escapes the next byte, including a line break.
    fn backtick(&mut self) {
        self.i += 1;
        if self.i >= self.len {
            return;
        }
        if matches!(self.byte(), b'\r' | b'\n') {
            self.newline();
        } else {
            self.i += 1;
        }
    }

    fn skip_trivia(&mut self) -> bool {
        match self.byte() {
            b'\r' | b'\n' => self.newline(),
            b' ' | b'\t' => self.i += 1,
            b'`' => self.backtick(),
            _ => return false,
        }
        true
    }

    fn comment(&mut self) -> Option<Option<SyntaxResult>> {
        let byte = self.byte();
        if byte == b'<' && self.next_is(b'#') {
            return Some(self.block_comment());
        }
        if byte == b'#' && is_comment_boundary(self.previous()) {
            self.line_comment();
            return Some(None);
        }
        None
    }

    fn block_comment(&mut self) -> Option<SyntaxResult> {
        let start_line = self.line;
        self.token();
        self.i += 2;
        while self.i < self.len {
            if self.byte() == b'#' && self.next_is(b'>') {
                self.i += 2;
                return None;
            }
            if matches!(self.byte(), b'\r' | b'\n') {
                self.newline();
            } else {
                self.i += 1;
            }
        }
        self.failure(
            PS_SYNTAX_ERR_UNTERMINATED_BLOCK_COMMENT,
            start_line,
            format!("Unterminated block comment starting at line {start_line}."),
        )
    }

    fn line_comment(&mut self) {
        self.token();
        self.i += 1;
        while self.i < self.len && !matches!(self.byte(), b'\n' | b'\r') {
            self.i += 1;
        }
    }

    fn quoted_or_variable(&mut self) -> Option<Option<SyntaxResult>> {
        let byte = self.byte();
        if byte == b'@' {
            if let Some(result) = self.here_string() {
                return Some(result);
            }
        }
        if byte == b'\'' && is_quote_boundary(self.previous()) {
            return Some(self.single_quote());
        }
        if byte == b'"' && is_quote_boundary(self.previous()) {
            self.token();
            self.in_double_quote = Some(self.line);
            self.i += 1;
            return Some(None);
        }
        if byte == b'$' && self.next_is(b'{') {
            return Some(self.braced_variable());
        }
        None
    }

    // None means "not a here-string header", so the caller scans `@` as a word.
    fn here_string(&mut self) -> Option<Option<SyntaxResult>> {
        let (quote, body_start) = match_here_string_header(self.bytes, self.i)?;
        let start_line = self.line;
        self.token();
        self.line = self.line.saturating_add(1);
        self.i = body_start;
        while self.i < self.len {
            // The terminator must sit at the start of a line.
            if self.byte() == quote && self.next_is(b'@') {
                self.i += 2;
                return Some(None);
            }
            while self.i < self.len && !matches!(self.byte(), b'\n' | b'\r') {
                self.i += 1;
            }
            if self.i < self.len {
                self.newline();
            }
        }
        Some(self.failure(
            PS_SYNTAX_ERR_UNTERMINATED_HERE_STRING,
            start_line,
            format!("Unterminated here-string starting at line {start_line}."),
        ))
    }

    fn single_quote(&mut self) -> Option<SyntaxResult> {
        let start_line = self.line;
        self.token();
        self.i += 1;
        while self.i < self.len {
            if self.byte() == b'\'' {
                if self.next_is(b'\'') {
                    self.i += 2;
                    continue;
                }
                self.i += 1;
                return None;
            }
            if matches!(self.byte(), b'\r' | b'\n') {
                self.newline();
            } else {
                self.i += 1;
            }
        }
        self.failure(
            PS_SYNTAX_ERR_UNTERMINATED_STRING,
            start_line,
            format!("Unterminated single-quoted string starting at line {start_line}."),
        )
    }

    fn braced_variable(&mut self) -> Option<SyntaxResult> {
        let start_line = self.line;
        self.token();
        self.i += 2;
        while self.i < self.len {
            if self.byte() == b'`' {
                self.i += 1;
                if self.i < self.len {
                    if self.byte() == b'\n' {
                        self.line = self.line.saturating_add(1);
                    }
                    self.i += 1;
                }
                continue;
            }
            if self.byte() == b'}' {
                self.i += 1;
                return None;
            }
            if matches!(self.byte(), b'\r' | b'\n') {
                self.newline();
            } else {
                self.i += 1;
            }
        }
        self.failure(
            PS_SYNTAX_ERR_UNTERMINATED_VARIABLE,
            start_line,
            format!("Unterminated braced variable starting at line {start_line}."),
        )
    }

    fn double_quote_body(&mut self) -> Option<SyntaxResult> {
        let open_line = self.in_double_quote?;
        match self.byte() {
            b'`' => {
                self.backtick();
                None
            }
            b'"' => {
                if self.next_is(b'"') {
                    // A doubled quote inside the string is a literal quote.
                    self.i += 2;
                } else {
                    self.in_double_quote = None;
                    self.i += 1;
                }
                None
            }
            b'$' if self.next_is(b'(') => self.open_sub_expression(open_line),
            _ if matches!(self.byte(), b'\r' | b'\n') => {
                self.newline();
                None
            }
            _ => {
                self.i += 1;
                None
            }
        }
    }

    fn open_sub_expression(&mut self, open_line: u32) -> Option<SyntaxResult> {
        if let Some(error) = self.depth_exceeded() {
            return Some(error);
        }
        self.saved_double_quotes.push(open_line);
        self.in_double_quote = None;
        self.stack
            .push((DelimiterKind::SubExprInDoubleQuote, self.line));
        self.token();
        self.i += 2;
        None
    }

    fn delimiter(&mut self) -> Option<Option<SyntaxResult>> {
        if let Some(kind) = opener_kind(self.byte()) {
            return Some(self.open_delimiter(kind));
        }
        if let Some(kind) = closer_kind(self.byte()) {
            return Some(self.close_delimiter(kind));
        }
        None
    }

    fn open_delimiter(&mut self, kind: DelimiterKind) -> Option<SyntaxResult> {
        if let Some(error) = self.depth_exceeded() {
            return Some(error);
        }
        self.stack.push((kind, self.line));
        self.token();
        self.i += 1;
        None
    }

    fn close_delimiter(&mut self, kind: DelimiterKind) -> Option<SyntaxResult> {
        let closer = kind.expected_closer();
        self.token();
        let Some((top, _open_line)) = self.stack.pop() else {
            return self.failure(
                PS_SYNTAX_ERR_UNMATCHED_CLOSER,
                self.line,
                format!("Unexpected closing token '{closer}' at line {}.", self.line),
            );
        };
        if top.expected_closer() != closer {
            return self.failure(
                PS_SYNTAX_ERR_UNMATCHED_CLOSER,
                self.line,
                format!(
                    "Mismatched closing token '{closer}' at line {}; expected '{}'.",
                    self.line,
                    top.expected_closer()
                ),
            );
        }
        if top == DelimiterKind::SubExprInDoubleQuote {
            self.in_double_quote = self.saved_double_quotes.pop();
        }
        self.i += 1;
        None
    }

    fn regular_token(&mut self) {
        let byte = self.byte();
        self.token();
        self.i += 1;
        if is_bareword_byte(byte) {
            while self.i < self.len && is_bareword_byte(self.byte()) {
                self.i += 1;
            }
        }
    }

    fn finish(self) -> SyntaxResult {
        if let Some(open_line) = self.in_double_quote {
            return SyntaxResult::err(
                PS_SYNTAX_ERR_UNTERMINATED_STRING,
                open_line,
                self.token_count,
                format!("Unterminated double-quoted string starting at line {open_line}."),
            );
        }
        if let Some((kind, open_line)) = self.stack.last().copied() {
            return SyntaxResult::err(
                PS_SYNTAX_ERR_UNCLOSED_DELIMITER,
                open_line,
                self.token_count,
                format!(
                    "Missing closing '{}' for '{}' opened at line {open_line}.",
                    kind.expected_closer(),
                    kind.opener_char()
                ),
            );
        }
        SyntaxResult::ok(self.token_count)
    }
}

fn opener_kind(byte: u8) -> Option<DelimiterKind> {
    match byte {
        b'(' => Some(DelimiterKind::Paren),
        b'{' => Some(DelimiterKind::Brace),
        b'[' => Some(DelimiterKind::Bracket),
        _ => None,
    }
}

fn closer_kind(byte: u8) -> Option<DelimiterKind> {
    match byte {
        b')' => Some(DelimiterKind::Paren),
        b'}' => Some(DelimiterKind::Brace),
        b']' => Some(DelimiterKind::Bracket),
        _ => None,
    }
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
