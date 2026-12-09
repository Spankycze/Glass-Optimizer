//! Decides what a command-line tool already said.
//!
//! `bcdedit`, `netsh`, a Guru3D thread page and WMI hand over text, and managed
//! code asks that text a yes/no question with a regular expression. The question
//! is a fixed rule, the text is already in the caller's hand, and the answer is
//! a verdict the caller branches on - so the rule belongs beside the reader that
//! produced the text rather than in a pattern string compiled at the call site.
//!
//! Each function reproduces the .NET expression it was ported from over the
//! UTF-16 units a managed string is made of, and refuses (`None`) wherever the
//! two engines could disagree:
//!
//! * `^` and `$` are only trusted on LF and CRLF, so a lone CR, U+0085, U+2028
//!   or U+2029 anywhere in the text is a refusal.
//! * ignore-case is modelled per unit as an upper case, so a unit whose lower
//!   case is a sequence, whose two cases disagree about being an ASCII letter,
//!   or that is a surrogate unit is a refusal.
//! * `\d` counts every Unicode decimal digit, so a non-ASCII digit is a
//!   refusal.
//!
//! Split along its seams: the shared unit constants and the exports stay here,
//! the UTF-16 readers live in `text`, the refusal guards in `provability`, the
//! yes/no rules in `verdicts`, the text captures in `captures` and the tests in
//! `tests`. Every export and its answer stays unchanged.

mod captures;
mod provability;
mod text;
mod verdicts;

#[cfg(test)]
mod tests;

pub use self::captures::*;
pub(crate) use self::provability::*;
pub(crate) use self::text::*;
pub use self::verdicts::*;

const LINE_FEED: u16 = 0x000A;
const DIGIT_0: u16 = 0x0030;
const DIGIT_1: u16 = 0x0031;
const HYPHEN: u16 = 0x002D;
