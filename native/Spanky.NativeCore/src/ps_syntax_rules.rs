//! Pure PowerShell 7 lexical tokenization, structural syntax pre-validation,
//! `pwsh` parser output classification, and `PATH` candidate normalization for
//! `PowerShellSyntaxService`.
//!
//! Split along its seams: the UTF-8 out-buffer writer, the delimiter vocabulary
//! and token boundaries, the lexer that pre-validates a script, the `pwsh`
//! parser output classifier and the `PATH` candidate normalization. Every export
//! and its ABI stays unchanged.

mod buffer;
mod delimiters;
mod paths;
mod pwsh_parse;
mod syntax;

use crate::net_semantics::is_cs_whitespace;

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

fn trim_cs_whitespace(text: &str) -> &str {
    text.trim_matches(is_cs_whitespace)
}
