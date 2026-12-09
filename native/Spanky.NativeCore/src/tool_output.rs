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

mod captures;
mod provability;
#[cfg(test)]
mod tests;
mod text;
mod verdicts;

pub(crate) use captures::*;
pub(crate) use provability::*;
pub(crate) use text::*;
pub(crate) use verdicts::*;

const LINE_FEED: u16 = 0x000A;

const CARRIAGE_RETURN: u16 = 0x000D;

const DIGIT_0: u16 = 0x0030;

const DIGIT_1: u16 = 0x0031;

const DIGIT_2: u16 = 0x0032;

const DIGIT_3: u16 = 0x0033;

const DIGIT_5: u16 = 0x0035;

const DIGIT_7: u16 = 0x0037;

const DIGIT_8: u16 = 0x0038;

const DIGIT_9: u16 = 0x0039;

const HYPHEN: u16 = 0x002D;

const UNDERSCORE: u16 = 0x005F;

/// One value per alternation branch, in the order the managed pattern lists them.
const PLATFORM_CLOCK_VALUES: [&str; 4] = ["Yes", "True", "No", "False"];

const TRANSITION_KEYWORDS: [&str; 6] = [
    "teredo",
    "isatap",
    "6to4",
    "privacy",
    "temporary",
    "randomize",
];

const TRANSITION_DISABLED: [&str; 3] = ["disabled", "zakáz", "vypnut"];

const FAMILY_DIGITS: [u16; 4] = [DIGIT_3, DIGIT_5, DIGIT_7, DIGIT_9];

const RYZEN_CURRENT: [u16; 3] = [DIGIT_7, DIGIT_8, DIGIT_9];

const RYZEN_PREVIOUS: [u16; 2] = [DIGIT_3, DIGIT_5];

/// `GpuDriverService.IsExostenzaCompatible`, both needles.
const EXOSTENZA_VENDOR: &str = "NVIDIA";

const EXOSTENZA_MODEL: &str = "RTX";

/// The rule `spanky_read_tool_text_capture_utf8` is asked for. Each of these
/// replaces one managed `Regex.Match` over text a tool or the app itself wrote.
pub(crate) const CAPTURE_TRIM_NOTIFY: u32 = 1;

pub(crate) const CAPTURE_LAST_ACCESS: u32 = 2;

pub(crate) const EQUALS: u16 = 0x003D;
