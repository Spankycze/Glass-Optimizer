use super::*;
use super::part1::*;

impl<'a> Scanner<'a> {

    pub(super) fn single_quote(&mut self) -> Option<SyntaxResult> {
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

    pub(super) fn braced_variable(&mut self) -> Option<SyntaxResult> {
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

    pub(super) fn double_quote_body(&mut self) -> Option<SyntaxResult> {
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

    pub(super) fn open_sub_expression(&mut self, open_line: u32) -> Option<SyntaxResult> {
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

    pub(super) fn delimiter(&mut self) -> Option<Option<SyntaxResult>> {
        if let Some(kind) = opener_kind(self.byte()) {
            return Some(self.open_delimiter(kind));
        }
        if let Some(kind) = closer_kind(self.byte()) {
            return Some(self.close_delimiter(kind));
        }
        None
    }

    pub(super) fn open_delimiter(&mut self, kind: DelimiterKind) -> Option<SyntaxResult> {
        if let Some(error) = self.depth_exceeded() {
            return Some(error);
        }
        self.stack.push((kind, self.line));
        self.token();
        self.i += 1;
        None
    }

    pub(super) fn close_delimiter(&mut self, kind: DelimiterKind) -> Option<SyntaxResult> {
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

    pub(super) fn regular_token(&mut self) {
        let byte = self.byte();
        self.token();
        self.i += 1;
        if is_bareword_byte(byte) {
            while self.i < self.len && is_bareword_byte(self.byte()) {
                self.i += 1;
            }
        }
    }

    pub(super) fn finish(self) -> SyntaxResult {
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

pub(super) fn opener_kind(byte: u8) -> Option<DelimiterKind> {
    match byte {
        b'(' => Some(DelimiterKind::Paren),
        b'{' => Some(DelimiterKind::Brace),
        b'[' => Some(DelimiterKind::Bracket),
        _ => None,
    }
}

pub(super) fn closer_kind(byte: u8) -> Option<DelimiterKind> {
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
