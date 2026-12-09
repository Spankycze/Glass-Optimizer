//! Decodes the message a PowerShell host writes when its error stream is
//! redirected, and cleans what is left of it.
//!
//! `PowerShellCenterService.CleanPowerShellMessage` takes the raw standard
//! error or standard output text that is already in the caller's hand and
//! answers it with the text the UI shows. The rule is a fixed pipeline - detect
//! the CLIXML envelope, pull the `<S S="Error">` and `<S S="Output">` streams
//! out of it, HTML-decode them, drop the `_xHHHH_` transport escapes and the
//! ANSI control sequences, and trim - so it lives here next to the reader that
//! produced the text instead of in a pattern compiled at the call site.
//!
//! The named-entity lookup is the runtime's own table: 253 entries keyed by
//! `HtmlEntities.ToUInt64Key`, which packs at most eight units of 0x00FF or
//! less, most significant first, and answers with a single character. That key
//! is reproduced unit for unit, so an entity whose name starts with a unit
//! above 0x00FF and a name that is shorter by one leading unit land on the same
//! key here exactly as they do in `System.Net.WebUtility`.
//!
//! Everything else is the same fail-closed discipline the tool-output verdicts
//! use. The function answers `None` - and the caller keeps its own pipeline -
//! when:
//!
//! * the text carries NUL anywhere, because the ABI reads a NUL-terminated
//!   string and would see a shorter message than the managed caller did;
//! * the text carries a unit whose case fold the two models could read
//!   differently, which is also why every surrogate unit is a refusal (the
//!   detection and the marker removal are both case-insensitive);
//! * a numeric entity body contains whitespace or a sign, because .NET parses
//!   it with `NumberStyles.Integer`, which accepts both and was not measured
//!   here;
//! * decoding would hand back NUL, which cannot cross the boundary.
//!
//! Split along its seams: the CLIXML envelope detection and its record
//! extraction, `WebUtility.HtmlDecode` over one record, the runtime's own
//! entity table, and the cleaning passes the entry point chains. Every export
//! stays unchanged.

mod clean;
mod entities;
mod html;
mod streams;

use crate::tool_output::is_ascii_digit;

pub use clean::clean_powershell_message;
pub(crate) use html::html_decode;

const LINE_FEED: u16 = 0x000A;
const CARRIAGE_RETURN: u16 = 0x000D;
const AMPERSAND: u16 = 0x0026;
const SEMICOLON: u16 = 0x003B;
const HASH: u16 = 0x0023;
const UNDERSCORE: u16 = 0x005F;
const OPEN_BRACKET: u16 = 0x005B;
const LOWER_X: u16 = 0x0078;
const UPPER_X: u16 = 0x0058;
const PLUS: u16 = 0x002B;
const HYPHEN: u16 = 0x002D;
const ESCAPE: u16 = 0x001B;

fn is_ascii_hex(unit: u16) -> bool {
    is_ascii_digit(unit) || matches!(unit, 0x0041..=0x0046 | 0x0061..=0x0066)
}

#[cfg(test)]
mod tests;
