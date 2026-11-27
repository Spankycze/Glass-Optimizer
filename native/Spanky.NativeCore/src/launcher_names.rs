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

fn is_part(unit: u16) -> bool {
    is_letter_or_digit(unit) || matches!(unit, UNDERSCORE | HYPHEN | FULL_STOP)
}

/// `ContainsWholeName`: does `name` sit in `text` with a non-word unit on each
/// side? `executable_suffix` lets a process name keep its `.exe`.
///
/// `None` is the absence of a verdict: the needle reaches outside ASCII, so
/// neither the measured no-fold rule nor a case table the two engines share can
/// say what an ignore-case search does with it.
pub fn whole_name_is_named(text: &[u16], name: &[u16], executable_suffix: bool) -> Option<bool> {
    const STACK_NEEDLE_UNITS: usize = 64;
    let mut stack = [0u16; STACK_NEEDLE_UNITS];
    let needle: Cow<'_, [u16]> = if name.len() <= STACK_NEEDLE_UNITS {
        for (slot, &unit) in stack[..name.len()].iter_mut().zip(name) {
            *slot = ascii_fold(unit)?;
        }
        Cow::Borrowed(&stack[..name.len()])
    } else {
        Cow::Owned(ascii_needle(name)?)
    };
    if units_are_blank(text) || units_are_blank(name) {
        return Some(false);
    }
    whole_name_with_needle(text, needle.as_ref(), executable_suffix)
}

fn whole_name_with_needle(text: &[u16], needle: &[u16], executable_suffix: bool) -> Option<bool> {
    let mut offset = 0usize;
    while let Some(at) = find(text, offset, needle) {
        let end = at + needle.len();
        let left = at == 0 || !is_part(text[at - 1]);
        let mut right = end == text.len() || !is_part(text[end]);
        if !right && executable_suffix && matches_ascii_literal_at(text, end, EXECUTABLE_SUFFIX) {
            let after = end + EXECUTABLE_SUFFIX.len();
            right = after == text.len() || !is_part(text[after]);
        }
        if left && right {
            return Some(true);
        }
        offset = at + 1;
    }
    Some(false)
}

/// `StartupMatches` over one startup entry. `names` is the launcher's process
/// list, one name to a LF-separated line, which is how the caller's table
/// reaches the core.
///
/// A refusal is collected rather than returned: the managed loop stops at the
/// first name that matches, so a name this codec cannot answer only matters
/// when nothing later on matches either. A match is the answer even beside an
/// unanswered name; a miss with an unanswered name beside it is no answer, and
/// the entry goes back to the managed rule whole.
pub fn startup_matches(
    launcher: &[u16],
    names: &[u16],
    entry: &[u16],
    command: &[u16],
) -> Option<bool> {
    let mut declined = false;
    for (text, name) in [(entry, launcher), (command, launcher)] {
        match whole_name_is_named(text, name, false) {
            Some(true) => return Some(true),
            Some(false) => {}
            None => declined = true,
        }
    }
    for name in names.split(|&unit| unit == LINE_FEED) {
        if GENERIC_PROCESS_NAMES
            .iter()
            .any(|literal| equals_ascii_literal(name, literal) == Some(true))
        {
            continue;
        }
        match whole_name_is_named(command, name, true) {
            Some(true) => return Some(true),
            Some(false) => {}
            None => declined = true,
        }
    }
    if declined {
        return None;
    }
    Some(false)
}

/// The next window that reads as the needle, starting at or after `from`.
fn find(text: &[u16], from: usize, needle: &[u16]) -> Option<usize> {
    if text.len() < needle.len() || from + needle.len() > text.len() {
        return None;
    }
    (from..text.len() - needle.len() + 1).find(|&at| matches_ascii_at(text, at, needle))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn units(text: &str) -> Vec<u16> {
        text.encode_utf16().collect()
    }

    fn named(text: &str, name: &str, suffix: bool) -> Option<bool> {
        whole_name_is_named(&units(text), &units(name), suffix)
    }

    fn matches(launcher: &str, names: &[&str], entry: &str, command: &str) -> Option<bool> {
        startup_matches(
            &units(launcher),
            &units(&names.join("\n")),
            &units(entry),
            &units(command),
        )
    }

    #[test]
    fn every_needle_the_rule_names_is_ascii() {
        // The whole design rests on it: an ASCII needle is one no unit outside
        // ASCII can fold onto, so the rule answers instead of declining.
        for needle in GENERIC_PROCESS_NAMES {
            assert!(
                ascii_word(needle).len() == needle.encode_utf16().count(),
                "{needle} is not pure ASCII"
            );
        }
        assert_eq!(
            ascii_word(EXECUTABLE_SUFFIX).len(),
            EXECUTABLE_SUFFIX.encode_utf16().count()
        );
        assert_eq!(ascii_word(EXECUTABLE_SUFFIX).len(), 4);
    }

    #[test]
    fn the_nine_startup_fixtures_answer_what_the_managed_rule_answers() {
        // The same fixtures `RunStartupMatchingSmoke` carries, so the shipped
        // safety expectations and this codec cannot drift apart unnoticed.
        for (launcher, names, entry, command, expected) in [
            (
                "Battle.net",
                &["Battle.net", "Agent"][..],
                "Battle.net",
                r"C:\Games\Battle.net\Battle.net.exe",
                true,
            ),
            (
                "Battle.net",
                &["Battle.net", "Agent"],
                "SecurityAgent",
                r"C:\Tools\SecurityAgent.exe",
                false,
            ),
            (
                "Battle.net",
                &["Battle.net", "Agent"],
                "Backup Agent",
                r"C:\Tools\Agent.exe",
                false,
            ),
            (
                "Discord",
                &["Discord"],
                "Update",
                r"C:\User\Discord\Update.exe --processStart Discord.exe",
                true,
            ),
            (
                "Discord",
                &["Discord"],
                "Discordant Helper",
                r"C:\Tools\Discordant.exe",
                false,
            ),
            (
                "Steam",
                &["steamwebhelper"],
                "Steamroller",
                r"C:\Tools\steamwebhelper2.exe",
                false,
            ),
            (
                "Steam",
                &["steamwebhelper"],
                "Steam",
                r"C:\Games\Steam\steam.exe",
                true,
            ),
            (
                "Epic Games",
                &["EpicWebHelper"],
                "Epic Launcher",
                r"C:\Games\EpicWebHelper.exe",
                true,
            ),
            (
                "Ubisoft Connect",
                &["upc", "UbisoftConnect"],
                "BackupUPC",
                r"C:\Tools\Backupupc.exe",
                false,
            ),
        ] {
            assert_eq!(
                matches(launcher, names, entry, command),
                Some(expected),
                "{launcher} against {entry:?}"
            );
        }
    }

    #[test]
    fn a_brand_surrounded_by_word_units_is_not_the_launcher() {
        for (text, name) in [
            ("SecurityAgent", "Agent"),
            ("Discordant Helper", "Discord"),
            ("C:\\Tools\\Steamroller\\app.exe", "Steam"),
            ("MyBattle.net", "Battle.net"),
        ] {
            assert_eq!(named(text, name, false), Some(false), "accepted {text}");
        }
        for (text, name) in [
            ("Backup Agent", "Agent"),
            ("C:\\Games\\Steam\\steam.exe", "Steam"),
            (r"C:\Tools\Battle.net\Battle.net.exe", "Battle.net"),
        ] {
            assert_eq!(named(text, name, false), Some(true), "rejected {text}");
        }
    }

    #[test]
    fn a_process_name_may_keep_its_executable_suffix_and_nothing_longer() {
        assert_eq!(
            named(r"C:\Games\Steam\steamwebhelper.exe", "steamwebhelper", true),
            Some(true)
        );
        assert_eq!(
            named(r"C:\Games\Steam\STEAMWEBHELPER.EXE", "steamwebhelper", true),
            Some(true)
        );
        assert_eq!(
            named(
                r"C:\Games\Steam\steamwebhelper2.exe",
                "steamwebhelper",
                true
            ),
            Some(false)
        );
        assert_eq!(
            named(r"C:\Games\Steam\steamwebhelperx", "steamwebhelper", true),
            Some(false)
        );
        // Without the flag the same command line is not a match: a launcher brand
        // has to be the brand, not the executable it was started as.
        assert_eq!(
            named(
                r"C:\Games\Steam\steamwebhelper.exe",
                "steamwebhelper",
                false
            ),
            Some(false)
        );
        // A name that reaches the end of the text has no unit to its right.
        assert_eq!(named("steamwebhelper", "steamwebhelper", true), Some(true));
        assert_eq!(
            named("steamwebhelper.exe", "steamwebhelper", true),
            Some(true)
        );
        assert_eq!(
            named("steamwebhelper.e", "steamwebhelper", true),
            Some(false)
        );
    }

    #[test]
    fn a_separator_is_not_a_word_unit_and_a_letter_or_digit_is() {
        for text in [
            "Steam;Discord",
            "Steam+Discord",
            "\"Discord\"",
            "Steam\\Discord",
            "Steam/Discord",
            "  Discord  ",
            "Discord\t",
        ] {
            assert_eq!(
                named(text, "Discord", false),
                Some(true),
                "rejected {text:?}"
            );
        }
        for text in [
            "Discord0",
            "Discordž",
            "DiscordA",
            "Discord_2",
            "Discord-r",
            "Discord.exe",
        ] {
            assert_eq!(
                named(text, "Discord", false),
                Some(false),
                "accepted {text}"
            );
        }
    }

    #[test]
    fn a_unit_outside_ascii_is_no_word_unit_than_an_accented_letter_is_one() {
        // `IsPart` is `char.IsLetterOrDigit` plus the three separators, so a
        // hyphen holds a name together exactly as a letter does - unlike `\b`,
        // which counts it as a boundary. The managed smoke list depends on that:
        // `EpicWebHelper.exe` is a match, and nothing with an extra letter on
        // either side is.
        for text in [
            "SpustitDiscord",
            "Spustit-Discord",
            "Spustit_Discord",
            "Spustit.Discord",
        ] {
            assert_eq!(
                named(text, "Discord", false),
                Some(false),
                "accepted {text}"
            );
        }
        assert_eq!(named("Č Discord", "Discord", false), Some(true));
        assert_eq!(named("Č Discordá", "Discord", false), Some(false));
        // A surrogate pair is two units and neither is a letter or a digit, so
        // it is a boundary - which is how the managed index expression reads it.
        assert_eq!(named("\u{1F600}Discord", "Discord", false), Some(true));
        assert_eq!(named("Discord\u{1F600}", "Discord", false), Some(true));
        assert_eq!(named("Discord\u{1F600}.exe", "Discord", true), Some(true));
    }

    #[test]
    fn blank_and_short_text_answer_and_only_a_needle_outside_ascii_is_declined() {
        for (text, name) in [
            ("", "Discord"),
            (" ", "Discord"),
            ("\t\n ", "Discord"),
            ("C:\\Games\\Discord", ""),
            ("C:\\Games\\Discord", " "),
        ] {
            assert_eq!(named(text, name, false), Some(false), "{text:?} {name:?}");
        }
        assert_eq!(
            named("C:\\Hry\\Discord\\Discord.exe", "Discord", false),
            Some(true)
        );
        assert_eq!(named("Hra", "Discord", false), Some(false));
        // The one refusal: a name that is not ASCII. Nothing the shipped table
        // holds is such a name, so this only closes the rule against a future
        // launcher whose brand carries a unit the two engines could read apart.
        assert_eq!(named("C:\\Games\\Discord", "Disc\u{00F3}rd", false), None);
        assert_eq!(named("C:\\Games\\Discord", "Discord\u{0131}", false), None);
        assert_eq!(named("C:\\Games\\Discord", "Discord\u{1F600}", false), None);
    }

    #[test]
    fn a_generic_process_name_is_evidence_only_beside_the_brand() {
        // The managed rule refuses `Agent` and `upc` whatever their spelling, so
        // a command line that only names one of them is not the launcher's.
        for names in [
            &["Agent"][..],
            &["agent"],
            &["AGENT"],
            &["upc"],
            &["UPC"],
            &["Battle.net", "Agent"],
        ] {
            assert_eq!(
                matches(
                    "Battle.net",
                    names,
                    "Updater",
                    r"C:\Tools\SecurityAgent.exe"
                ),
                Some(false),
                "{names:?}"
            );
        }
        assert_eq!(
            matches(
                "Battle.net",
                &["Agent"],
                "Battle.net Updater",
                r"C:\Tools\anything.exe"
            ),
            Some(true),
            "the brand alone should have matched"
        );
        // A name that is not generic still counts on its own.
        assert_eq!(
            matches(
                "Ubisoft Connect",
                &["upc", "UbisoftConnect"],
                "Gamer",
                r"C:\Tools\UbisoftConnect.exe"
            ),
            Some(true)
        );
    }

    #[test]
    fn an_empty_list_and_a_repeat_are_answered_the_way_the_loop_reads_them() {
        assert_eq!(
            matches("Steam", &[], "Steam", r"C:\Games\Steam\steam.exe"),
            Some(true)
        );
        assert_eq!(
            matches("Steam", &[], "Nothing", r"C:\Games\Other\app.exe"),
            Some(false)
        );
        assert_eq!(
            matches(
                "Steam",
                &["steamwebhelper", "steamwebhelper"],
                "Nothing",
                r"C:\A\steamwebhelper.exe"
            ),
            Some(true)
        );
        // An empty line in the list is a blank name, which the managed rule
        // refuses before it searches.
        assert_eq!(
            matches("Steam", &["steamwebhelper", ""], "Nothing", r"C:\A\b.exe"),
            Some(false)
        );
    }

    #[test]
    fn a_needle_outside_ascii_in_the_list_declines_the_whole_entry() {
        // The verdict cannot be made by skipping the one name: a match on a
        // later name would be a different answer from the managed loop's, so the
        // entry goes back to the managed rule whole.
        let names = "Disc\u{00F3}rd\nDiscord";
        assert_eq!(
            matches(
                "Other",
                &[names],
                "Nothing",
                r"C:\Games\Discord\Discord.exe"
            ),
            Some(true)
        );
        assert_eq!(
            matches(
                "Other",
                &[&format!("{names}\u{212A}")],
                "Nothing",
                "C:\\A\\b.exe"
            ),
            None
        );
    }
}
