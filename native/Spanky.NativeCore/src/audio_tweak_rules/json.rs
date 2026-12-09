//! Minimal strict JSON reader used by the journal parser.

use super::codes::*;

/// Escapes whose meaning is one fixed character.
const SIMPLE_ESCAPES: [(u8, char); 8] = [
    (b'"', '"'),
    (b'\\', '\\'),
    (b'/', '/'),
    (b'b', '\u{0008}'),
    (b'f', '\u{000C}'),
    (b'n', '\n'),
    (b'r', '\r'),
    (b't', '\t'),
];

pub(crate) enum JsonValue {
    String(String),
    Bool(bool),
    Int32(i32),
    OtherNumber,
    Other,
}

pub(crate) struct JsonParser<'a> {
    pub(crate) bytes: &'a [u8],
    pub(crate) pos: usize,
}

impl<'a> JsonParser<'a> {
    pub(crate) fn new(text: &'a str) -> Self {
        Self {
            bytes: text.as_bytes(),
            pos: 0,
        }
    }

    pub(crate) fn peek(&self) -> Option<u8> {
        self.bytes.get(self.pos).copied()
    }

    pub(crate) fn skip_ws(&mut self) {
        while let Some(b) = self.peek() {
            if matches!(b, b' ' | b'\t' | b'\r' | b'\n') {
                self.pos += 1;
            } else {
                break;
            }
        }
    }

    pub(crate) fn expect_byte(&mut self, expected: u8) -> Result<(), i32> {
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

    pub(crate) fn parse_string(&mut self) -> Result<String, i32> {
        self.expect_byte(b'"')?;
        let mut out = String::new();
        while let Some(ch) = self.parse_string_char()? {
            out.push(ch);
        }
        Ok(out)
    }

    /// One character of a string body; `None` at the closing quote.
    fn parse_string_char(&mut self) -> Result<Option<char>, i32> {
        let Some(&byte) = self.bytes.get(self.pos) else {
            return Err(JOURNAL_ERR_INVALID_JSON);
        };
        if byte == b'"' {
            self.pos += 1;
            return Ok(None);
        }
        if byte == b'\\' {
            self.pos += 1;
            return self.parse_escape().map(Some);
        }
        if byte <= 0x1F {
            return Err(JOURNAL_ERR_INVALID_JSON);
        }
        self.parse_plain_char().map(Some)
    }

    /// One escape, read after its backslash has been consumed.
    fn parse_escape(&mut self) -> Result<char, i32> {
        let Some(&esc) = self.bytes.get(self.pos) else {
            return Err(JOURNAL_ERR_INVALID_JSON);
        };
        self.pos += 1;
        if esc == b'u' {
            return self.parse_unicode_escape();
        }
        SIMPLE_ESCAPES
            .iter()
            .find(|(byte, _)| *byte == esc)
            .map(|(_, ch)| *ch)
            .ok_or(JOURNAL_ERR_INVALID_JSON)
    }

    fn parse_unicode_escape(&mut self) -> Result<char, i32> {
        let code = self.parse_hex4()?;
        if (0xD800..=0xDBFF).contains(&code) {
            return self.parse_surrogate_pair(code);
        }
        if (0xDC00..=0xDFFF).contains(&code) {
            return Err(JOURNAL_ERR_INVALID_JSON);
        }
        char::from_u32(u32::from(code)).ok_or(JOURNAL_ERR_INVALID_JSON)
    }

    /// A high surrogate must be followed by `\uDC00..=\uDFFF`.
    fn parse_surrogate_pair(&mut self, code: u16) -> Result<char, i32> {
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
        let combined = 0x10000 + (((u32::from(code) - 0xD800) << 10) | (u32::from(low) - 0xDC00));
        char::from_u32(combined).ok_or(JOURNAL_ERR_INVALID_JSON)
    }

    /// Advance by one valid UTF-8 scalar from the validated `&str` slice.
    fn parse_plain_char(&mut self) -> Result<char, i32> {
        let rest =
            std::str::from_utf8(&self.bytes[self.pos..]).map_err(|_| JOURNAL_ERR_INVALID_JSON)?;
        let Some(ch) = rest.chars().next() else {
            return Err(JOURNAL_ERR_INVALID_JSON);
        };
        self.pos += ch.len_utf8();
        Ok(ch)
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

    pub(crate) fn skip_value(&mut self, depth: usize) -> Result<(), i32> {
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

    pub(crate) fn parse_scalar_or_skip(&mut self, depth: usize) -> Result<JsonValue, i32> {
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

#[cfg(test)]
mod tests {
    use super::*;

    fn parse(text: &str) -> Result<String, i32> {
        let mut parser = JsonParser::new(text);
        parser.parse_string()
    }

    #[test]
    fn simple_escapes_and_plain_text_are_decoded() {
        assert_eq!(parse(r#""plain""#).as_deref(), Ok("plain"));
        assert_eq!(parse(r#""a\tb\nc""#).as_deref(), Ok("a\tb\nc"));
        assert_eq!(
            parse(r#""quote\"slash\\solidus\/""#).as_deref(),
            Ok("quote\"slash\\solidus/")
        );
        assert_eq!(parse(r#""\b\f\r""#).as_deref(), Ok("\u{0008}\u{000C}\r"));
        // Multi-byte UTF-8 passes through as one scalar.
        assert_eq!(parse("\"žluťoučký\"").as_deref(), Ok("žluťoučký"));
        assert_eq!(parse(r#""""#).as_deref(), Ok(""));
    }

    #[test]
    fn unicode_escapes_cover_ascii_pairs_and_lone_surrogates() {
        assert_eq!(parse(r#""\u0041""#).as_deref(), Ok("A"));
        assert_eq!(parse(r#""\uD83D\uDE00""#).as_deref(), Ok("\u{1F600}"));
        // A high surrogate without a following low one is refused.
        assert_eq!(parse(r#""\uD83D""#), Err(JOURNAL_ERR_INVALID_JSON));
        assert_eq!(parse(r#""\uD83Dx""#), Err(JOURNAL_ERR_INVALID_JSON));
        assert_eq!(parse(r#""\uD83D\u0041""#), Err(JOURNAL_ERR_INVALID_JSON));
        // A lone low surrogate is refused too.
        assert_eq!(parse(r#""\uDE00""#), Err(JOURNAL_ERR_INVALID_JSON));
        assert_eq!(parse(r#""\uZZZZ""#), Err(JOURNAL_ERR_INVALID_JSON));
    }

    #[test]
    fn broken_strings_are_refused() {
        // Unterminated, raw control byte, unknown escape, bare backslash at the end.
        assert_eq!(parse("\"abc"), Err(JOURNAL_ERR_INVALID_JSON));
        assert_eq!(parse("\"a\nb\""), Err(JOURNAL_ERR_INVALID_JSON));
        assert_eq!(parse(r#""a\x""#), Err(JOURNAL_ERR_INVALID_JSON));
        assert_eq!(parse("\"a\\"), Err(JOURNAL_ERR_INVALID_JSON));
        assert_eq!(parse("no-quote"), Err(JOURNAL_ERR_INVALID_JSON));
    }
}
