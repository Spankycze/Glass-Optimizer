//! Strict RFC 8259 JSON scanner used by the journal parser: a full syntax pass first,
//! then scalar extraction for the three journal fields.

use super::codes::JOURNAL_ERR_INVALID_JSON;

const MAX_JSON_DEPTH: usize = 64;

pub(super) enum JsonValue {
    String(String),
    Bool(bool),
    Int32(i32),
    OtherNumber,
    Other,
}

pub(super) struct JsonParser<'a> {
    pub(super) bytes: &'a [u8],
    pub(super) pos: usize,
}

impl<'a> JsonParser<'a> {
    pub(super) fn new(text: &'a str) -> Self {
        Self {
            bytes: text.as_bytes(),
            pos: 0,
        }
    }

    pub(super) fn peek(&self) -> Option<u8> {
        self.bytes.get(self.pos).copied()
    }

    pub(super) fn skip_ws(&mut self) {
        while let Some(b) = self.peek() {
            if matches!(b, b' ' | b'\t' | b'\r' | b'\n') {
                self.pos += 1;
            } else {
                break;
            }
        }
    }

    pub(super) fn expect_byte(&mut self, expected: u8) -> Result<(), i32> {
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

    pub(super) fn parse_string(&mut self) -> Result<String, i32> {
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

    pub(super) fn skip_value(&mut self, depth: usize) -> Result<(), i32> {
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

    pub(super) fn parse_scalar_or_skip(&mut self, depth: usize) -> Result<JsonValue, i32> {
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
