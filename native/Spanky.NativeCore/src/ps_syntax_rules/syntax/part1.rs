use super::*;

impl SyntaxResult {
    pub(super) fn ok(token_count: u32) -> Self {
        Self {
            status: PS_SYNTAX_OK,
            line: 0,
            token_count,
            error_message: String::new(),
        }
    }

    pub(super) fn err(status: i32, line: u32, token_count: u32, error_message: String) -> Self {
        Self {
            status,
            line,
            token_count,
            error_message,
        }
    }
}

/// Scans a PowerShell UTF-8 script for lexical and structural syntax errors without evaluating it.
pub(super) fn validate_ps_syntax(script: &str) -> SyntaxResult {
    let mut scanner = Scanner::new(script);
    while scanner.i < scanner.len {
        if let Some(error) = scanner.step() {
            return error;
        }
    }
    scanner.finish()
}

impl<'a> Scanner<'a> {

    pub(super) fn new(script: &'a str) -> Self {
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

    pub(super) fn step(&mut self) -> Option<SyntaxResult> {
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

    pub(super) fn byte(&self) -> u8 {
        self.bytes[self.i]
    }

    pub(super) fn previous(&self) -> Option<u8> {
        if self.i > 0 {
            Some(self.bytes[self.i - 1])
        } else {
            None
        }
    }

    pub(super) fn next_is(&self, byte: u8) -> bool {
        self.i + 1 < self.len && self.bytes[self.i + 1] == byte
    }

    pub(super) fn token(&mut self) {
        self.token_count = self.token_count.saturating_add(1);
    }

    pub(super) fn failure(&self, status: i32, line: u32, message: String) -> Option<SyntaxResult> {
        Some(SyntaxResult::err(status, line, self.token_count, message))
    }

    pub(super) fn depth_exceeded(&self) -> Option<SyntaxResult> {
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

    pub(super) fn newline(&mut self) {
        let wide = self.byte() == b'\r' && self.next_is(b'\n');
        self.line = self.line.saturating_add(1);
        self.i += if wide { 2 } else { 1 };
    }

    // A backtick escapes the next byte, including a line break.

    pub(super) fn backtick(&mut self) {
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

    pub(super) fn skip_trivia(&mut self) -> bool {
        match self.byte() {
            b'\r' | b'\n' => self.newline(),
            b' ' | b'\t' => self.i += 1,
            b'`' => self.backtick(),
            _ => return false,
        }
        true
    }

    pub(super) fn comment(&mut self) -> Option<Option<SyntaxResult>> {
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

    pub(super) fn block_comment(&mut self) -> Option<SyntaxResult> {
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

    pub(super) fn line_comment(&mut self) {
        self.token();
        self.i += 1;
        while self.i < self.len && !matches!(self.byte(), b'\n' | b'\r') {
            self.i += 1;
        }
    }

    pub(super) fn quoted_or_variable(&mut self) -> Option<Option<SyntaxResult>> {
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

    pub(super) fn here_string(&mut self) -> Option<Option<SyntaxResult>> {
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
}
