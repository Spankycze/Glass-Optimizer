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

#[cfg(test)]
mod tests;

mod part1;
mod part2;

#[allow(unused_imports)]
pub use part2::{spanky_ps_validate_syntax_utf8};
