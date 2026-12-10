//! Which startup entry a launcher is allowed to have rewritten, answered by the
//! core.
//!
//! `LauncherGamingModeService.SetStartupAsync` walks the entries the user has
//! in their startup list and calls `StartupManagerService.SetEnabledAsync` for
//! every one `LauncherProcessMatcher.StartupMatches` claims belongs to a
//! launcher that was selected. That write is the reason the answer is here: a
//! match that is not real turns off something the user never named, and the
//! entry stays off until they find it.
//!
//! The rule is a whole-word search. The launcher's brand has to sit between two
//! characters that are not part of a word - so `SecurityAgent` and
//! `Backup Agent` are not `Agent`, `Discordant Helper` is not `Discord`, and
//! `steamwebhelper2.exe` is not `steamwebhelper` - and a process name is only
//! evidence on its own when the optional `.exe` suffix is allowed and the name
//! is not one of the two generic ones the managed rule refuses to act on
//! without the brand beside it.
//!
//! Two things make the answer exact rather than declined. `IsPart` is
//! `char.IsLetterOrDigit` on the single UTF-16 unit the managed index expression
//! yields - which is the same code point, so a surrogate half is category `Cs`
//! and not a word unit here either - and the whole table of needles is ASCII:
//! the eight launcher names and the eighteen process names the service ships.
//! An ASCII needle cannot be matched by a unit at or above U+0080, which is what
//! `tool_output::ascii_fold` says and the probe sweeps to keep honest, so a
//! Czech path or an accented display name in the text is answered, not refused.
//! A needle outside ASCII is the one thing this codec declines, and it is the
//! only thing that makes the answer `None`.
//!
//! The names the caller hands over are one per LF-separated line, which is the
//! only shape a C string can carry a list in. A process name that itself holds
//! an LF would be read as two names, so the caller keeps the managed rule for
//! that table; a NUL the reader could not carry in the first place.

use std::borrow::Cow;


use crate::net_semantics::{is_letter_or_digit, units_are_blank};

#[cfg(test)]
use crate::tool_output::ascii_word;

use crate::tool_output::{
    ascii_fold, ascii_needle, equals_ascii_literal, matches_ascii_at, matches_ascii_literal_at,
};


const LINE_FEED: u16 = 0x000A;

const FULL_STOP: u16 = 0x002E;

const HYPHEN: u16 = 0x002D;

const UNDERSCORE: u16 = 0x005F;

/// The suffix a process name in a command line may carry and still be that
/// name, which the managed rule spells in four units.
const EXECUTABLE_SUFFIX: &str = ".exe";

/// The two names that belong to so many unrelated programs that the launcher
/// brand has to be what matched.
const GENERIC_PROCESS_NAMES: [&str; 2] = ["Agent", "upc"];

mod part1;
mod part2;

#[allow(unused_imports)]
pub use part1::{whole_name_is_named};
#[allow(unused_imports)]
pub use part2::{startup_matches};
#[cfg(test)]
mod tests;
