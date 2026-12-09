//! Delimiter vocabulary, the nesting limit, and the token boundaries the lexer
//! branches on.

pub(super) const MAX_DELIMITER_DEPTH: usize = 1_024;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(super) enum DelimiterKind {
    Paren,
    Brace,
    Bracket,
    /// `$( ... )` subexpression nested inside a double-quoted string.
    SubExprInDoubleQuote,
}

impl DelimiterKind {
    pub(super) fn expected_closer(self) -> char {
        match self {
            Self::Paren | Self::SubExprInDoubleQuote => ')',
            Self::Brace => '}',
            Self::Bracket => ']',
        }
    }

    pub(super) fn opener_char(self) -> char {
        match self {
            Self::Paren | Self::SubExprInDoubleQuote => '(',
            Self::Brace => '{',
            Self::Bracket => '[',
        }
    }
}

pub(super) fn is_quote_boundary(prev: Option<u8>) -> bool {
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

pub(super) fn is_comment_boundary(prev: Option<u8>) -> bool {
    match prev {
        None => true,
        Some(b) => matches!(
            b,
            b' ' | b'\t'
                | b'\r'
                | b'\n'
                | b';'
                | b'('
                | b')'
                | b'{'
                | b'}'
                | b'['
                | b']'
                | b'|'
                | b','
                | b'&'
        ),
    }
}

pub(super) fn is_bareword_byte(b: u8) -> bool {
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
pub(super) fn match_here_string_header(bytes: &[u8], pos: usize) -> Option<(u8, usize)> {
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
