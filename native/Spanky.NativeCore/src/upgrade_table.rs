//! Reads the fixed-position upgrade table that `winget` prints.
//!
//! The table has no delimiters: its columns are the character offsets of the
//! header words, so the parse is arithmetic over UTF-16 code units. Doing it in
//! managed code meant walking the same text twice - once to find the separator
//! and once to slice every row - and the offsets are the whole contract, which
//! is exactly what belongs next to the reader that produces the rows.
//!
//! Everything here is index arithmetic over `u16` on purpose. A .NET string is
//! a sequence of UTF-16 units and `Substring`, `Trim`, `StartsWith` and
//! `IndexOf` all count units, so a UTF-8 reader would cut a package title at
//! the wrong place as soon as it carries a non-ASCII character.

/// Characters `char.IsWhiteSpace` accepts, and therefore the ones `Trim`
/// removes. Measured from the runtime rather than copied from a table: U+200B
/// is deliberately absent, U+0085 and U+00A0 are deliberately present.
pub(crate) const WHITESPACE: [u16; 25] = [
    0x0009, 0x000A, 0x000B, 0x000C, 0x000D, 0x0020, 0x0085, 0x00A0, 0x1680, 0x2000, 0x2001, 0x2002,
    0x2003, 0x2004, 0x2005, 0x2006, 0x2007, 0x2008, 0x2009, 0x200A, 0x2028, 0x2029, 0x202F, 0x205F,
    0x3000,
];

pub(crate) fn is_space(unit: u16) -> bool {
    WHITESPACE.contains(&unit)
}

/// `String.Trim()` over a unit slice.
pub(crate) fn trim(units: &[u16]) -> &[u16] {
    let start = units
        .iter()
        .position(|u| !is_space(*u))
        .unwrap_or(units.len());
    let end = units
        .iter()
        .rposition(|u| !is_space(*u))
        .map_or(start, |last| last + 1);
    if end <= start {
        return &[];
    }
    &units[start..end]
}

/// `String.IsNullOrWhiteSpace`.
fn is_blank(units: &[u16]) -> bool {
    trim(units).is_empty()
}

/// The upper case an ordinal-ignore-case comparison used, one unit at a time.
///
/// .NET folds each UTF-16 unit on its own, so a surrogate half keeps its value
/// even though the scalar it belongs to has a case mapping. A unit whose upper
/// case is a sequence (`ß`, the ligatures) also keeps its value, which is the
/// managed behaviour and the reason a needle can never appear through
/// expansion alone.
pub(crate) fn fold_unit(unit: u16) -> u16 {
    // ASCII is the only page where the per-unit rule is arithmetic: a lowercase
    // letter maps up by 0x20 and every other unit below 0x80 has no case at all.
    // A page-sized scan calls this once per unit, so it is settled without the
    // character lookup.
    if unit < 0x0080 {
        return if (0x0061..=0x007A).contains(&unit) {
            unit - 0x20
        } else {
            unit
        };
    }
    if (0xD800..=0xDFFF).contains(&unit) {
        return unit;
    }
    let Some(character) = char::from_u32(u32::from(unit)) else {
        return unit;
    };
    let mut upper = character.to_uppercase();
    match (upper.next(), upper.next()) {
        (Some(one), None) if one as u32 <= u32::from(u16::MAX) => one as u16,
        _ => unit,
    }
}

/// `String.IndexOf(value, StringComparison.OrdinalIgnoreCase)`, in units.
fn index_of(haystack: &[u16], needle: &str) -> i32 {
    let needle: Vec<u16> = needle.encode_utf16().map(fold_unit).collect();
    if needle.is_empty() {
        return 0;
    }
    if haystack.len() < needle.len() {
        return -1;
    }
    (0..=haystack.len() - needle.len())
        .find(|&start| {
            haystack[start..start + needle.len()]
                .iter()
                .zip(needle.iter())
                .all(|(here, want)| fold_unit(*here) == *want)
        })
        .map_or(-1, |start| start as i32)
}

/// `String.StartsWith(value, StringComparison.OrdinalIgnoreCase)`.
fn starts_with(haystack: &[u16], needle: &str) -> bool {
    index_of(haystack, needle) == 0
}

/// The separator rule: drop ASCII spaces, trim, then require eight or more
/// dashes and nothing else.
fn is_separator(units: &[u16]) -> bool {
    let without_spaces: Vec<u16> = units.iter().copied().filter(|u| *u != 0x0020).collect();
    let compact = trim(&without_spaces);
    compact.len() >= 8 && compact.iter().all(|u| *u == u16::from(b'-'))
}

/// `Slice(text, start, end)` of the managed reader, then trimmed.
fn column(line: &[u16], start: usize, end: usize) -> &[u16] {
    if start >= line.len() || end <= start {
        return &[];
    }
    trim(&line[start..end.min(line.len())])
}

/// Rejects an unpaired surrogate as no verdict. The managed reader keeps such a
/// unit in its string and slices around it, while re-encoding it lossily would
/// put a replacement character where the caller expects the original title.
fn surrogates_are_paired(text: &[u16]) -> bool {
    let mut index = 0;
    while index < text.len() {
        let unit = text[index];
        if (0xDC00..=0xDFFF).contains(&unit) {
            return false;
        }
        if (0xD800..=0xDBFF).contains(&unit) {
            let Some(&next) = text.get(index + 1) else {
                return false;
            };
            if !(0xDC00..=0xDFFF).contains(&next) {
                return false;
            }
            index += 2;
        } else {
            index += 1;
        }
    }
    true
}

fn text(units: &[u16]) -> Option<String> {
    if units.is_empty() {
        return Some(String::new());
    }
    String::from_utf16(units).ok()
}

/// One row per table line, as five caret-escaped cells.
///
/// `None` is no verdict, so the caller keeps its own reader. An empty string is
/// the verdict "this text holds no upgrade table", which is what the managed
/// parse answers for a missing separator or a misordered header.
pub fn rows(units: &[u16]) -> Option<String> {
    use std::fmt::Write;
    if is_blank(units) {
        return Some(String::new());
    }
    if !surrogates_are_paired(units) {
        return None;
    }

    let without_returns: Vec<u16> = units.iter().copied().filter(|u| *u != 0x000D).collect();
    let lines: Vec<&[u16]> = without_returns.split(|u| *u == 0x000A).collect();

    let separator = match lines.iter().position(|line| is_separator(line)) {
        Some(index) if index >= 1 => index,
        _ => return Some(String::new()),
    };
    let header = lines[separator - 1];
    let id_start = index_of(header, "Id");
    let installed_start = index_of(header, "Version");
    let available_start = index_of(header, "Available");
    let source_start = index_of(header, "Source");
    if id_start <= 0
        || installed_start <= id_start
        || available_start <= installed_start
        || source_start <= available_start
    {
        return Some(String::new());
    }
    let (id_start, installed_start, available_start, source_start) = (
        id_start as usize,
        installed_start as usize,
        available_start as usize,
        source_start as usize,
    );

    let mut output = String::with_capacity(4 * 1024);
    for line in &lines[separator + 1..] {
        if is_blank(line) {
            continue;
        }
        if starts_with(line, "The following") || starts_with(line, "No applicable") {
            break;
        }
        if line.len() <= source_start {
            continue;
        }
        let name = column(line, 0, id_start);
        let id = column(line, id_start, installed_start);
        let installed = column(line, installed_start, available_start);
        let available = column(line, available_start, source_start);
        let source = trim(&line[source_start..]);
        if name.is_empty() || id.is_empty() || available.is_empty() {
            continue;
        }
        let _ = writeln!(
            output,
            "{}\t{}\t{}\t{}\t{}",
            crate::reg_values::cell(text(name)),
            crate::reg_values::cell(text(id)),
            crate::reg_values::cell(text(installed)),
            crate::reg_values::cell(text(available)),
            crate::reg_values::cell(text(source))
        );
    }
    Some(output)
}

#[cfg(test)]
mod tests {
    use super::*;

    // The header the reader counts columns from: Id at unit 35, Version at 64,
    // Available at 79, Source at 94.
    const NAMES: &str =
        "  Name                             Id                           Version        Available      Source";
    const RULE: &str =
        "  -------------------------------- ------------ ---------------- ------------ -------";

    fn units_of(text: &str) -> Vec<u16> {
        text.encode_utf16().collect()
    }

    /// Lays one table line out over the header columns, the way the tool prints
    /// it: each field starts where its header word starts.
    fn row(name: &str, id: &str, installed: &str, available: &str, source: &str) -> String {
        format!("{name:<35}{id:<29}{installed:<15}{available:<15}{source}")
    }

    fn table(rows: &[String]) -> Vec<u16> {
        let mut text = String::from(NAMES);
        for line in std::iter::once(RULE).chain(rows.iter().map(String::as_str)) {
            text.push('\n');
            text.push_str(line);
        }
        text.push('\n');
        units_of(&text)
    }

    fn cells(output: &str) -> Vec<Vec<String>> {
        output
            .lines()
            .map(|line| line.split('\t').map(|cell| cell.to_string()).collect())
            .collect()
    }

    #[test]
    fn columns_follow_the_header_offsets() {
        let output = rows(&table(&[row(
            "  Microsoft Visual Studio Code",
            "Microsoft.VisualStudioCode",
            "1.85.0",
            "1.86.2",
            "winget",
        )]))
        .unwrap();
        let parsed = cells(&output);
        assert_eq!(parsed.len(), 1);
        assert_eq!(parsed[0].len(), 5);
        assert_eq!(parsed[0][0], "Microsoft Visual Studio Code");
        assert_eq!(parsed[0][1], "Microsoft.VisualStudioCode");
        assert_eq!(parsed[0][2], "1.85.0");
        assert_eq!(parsed[0][3], "1.86.2");
        assert_eq!(parsed[0][4], "winget");
    }

    #[test]
    fn an_empty_installed_column_is_still_a_row() {
        let output = rows(&table(&[row(
            "  Prázdný balíček",
            "Empty.Maybe",
            "",
            "1.1",
            "store",
        )]))
        .unwrap();
        let parsed = cells(&output);
        assert_eq!(parsed[0][2], "~");
        assert_eq!(parsed[0][3], "1.1");
    }

    #[test]
    fn a_longer_name_runs_into_the_next_column_as_the_tool_prints_it() {
        // The columns are cut at the header offsets, not reflowed: whatever does
        // not fit in the name belongs to the Id, which is what the managed
        // slice did with the same line.
        let output = rows(&table(&[row(
            "  A name far longer than the name column",
            "1.0",
            "1.0",
            "1.1",
            "winget",
        )]))
        .unwrap();
        let parsed = cells(&output);
        assert_eq!(parsed[0][0], "A name far longer than the name c");
        assert_eq!(parsed[0][1], "olumn1.0");
    }

    #[test]
    fn trailer_lines_end_the_scan() {
        let output = rows(&table(&[
            row("  A", "A", "1.0", "1.1", "winget"),
            "No applicable upgrade candidates were found.".to_string(),
            row("  B", "B", "1.0", "1.1", "winget"),
        ]))
        .unwrap();
        let parsed = cells(&output);
        assert_eq!(parsed.len(), 1);
        assert_eq!(parsed[0][0], "A");
    }

    #[test]
    fn rows_shorter_than_the_source_column_are_skipped() {
        let output = rows(&table(&[
            "  Short                             Short".to_string(),
            row("  Full", "Full", "1.0", "1.1", "winget"),
        ]))
        .unwrap();
        assert_eq!(cells(&output).len(), 1);
    }

    #[test]
    fn missing_or_misordered_header_columns_answer_no_rows() {
        let shifted =
            "  Name    Installed    Available    Source\n".to_string() + RULE + "\n  A  B  1.0\n";
        assert_eq!(rows(&units_of(&shifted)).unwrap(), "");
        assert_eq!(rows(&units_of("nonsense\n-------\n")).unwrap(), "");
        assert_eq!(
            rows(&units_of("-------\n  A  B  1.0  1.1  winget\n")).unwrap(),
            ""
        );
        assert_eq!(rows(&units_of("   \n")).unwrap(), "");
        assert_eq!(rows(&[]).unwrap(), "");
    }

    #[test]
    fn separator_needs_eight_dashes_and_no_other_char() {
        assert!(is_separator(&units_of("--------")));
        assert!(is_separator(&units_of("  ----------  ")));
        assert!(!is_separator(&units_of("-------")));
        assert!(!is_separator(&units_of("-------x")));
        // A tab is whitespace for Trim, so this line still separates the table.
        assert!(is_separator(&units_of("--------\t")));
        // Only the ASCII space is dropped before trimming, so a non-breaking
        // space inside the rule makes it no rule at all.
        assert!(!is_separator(&units_of("-------\u{a0}-------")));
    }

    #[test]
    fn trimming_uses_the_measured_whitespace_set() {
        assert!(is_space(0x0085) && is_space(0x00A0) && is_space(0x3000) && is_space(0x2028));
        assert!(!is_space(0x200B));
        assert!(!is_space(0x0000));
        assert_eq!(trim(&units_of("\u{a0}id\u{2028}")), vec![0x69, 0x64]);
        assert!(!trim(&units_of("\u{200b}x\u{200b}")).is_empty());
        assert!(is_blank(&units_of("\u{3000}\t")));
        assert!(!is_blank(&units_of("\u{200b}")));
    }

    #[test]
    fn offsets_and_folding_stay_in_utf16_units() {
        assert_eq!(index_of(&units_of(NAMES), "ID"), 35);
        assert_eq!(index_of(&units_of(NAMES), "Source"), 94);
        assert_eq!(index_of(&units_of("id"), "Id"), 0);
        assert_eq!(index_of(&units_of(NAMES), "Connector"), -1);
        // A character whose upper case is a sequence cannot form a needle.
        assert_eq!(index_of(&units_of("Idß"), "SS"), -1);
        // ı folds to I, exactly as the managed ordinal-ignore-case search did.
        assert_eq!(index_of(&units_of("ıVersion"), "Version"), 1);
        assert!(starts_with(&units_of("NO APPLICABLE x"), "No applicable"));
        assert!(!starts_with(&units_of(" x NO APPLICABLE"), "No applicable"));
        // Offsets count code units, the same thing a managed string indexes, so
        // an astral character is two columns wide here and two there.
        assert_eq!(index_of(&units_of("A\u{1F600}B Id"), "Id"), 5);
    }

    #[test]
    fn a_table_with_diacritics_keeps_its_columns() {
        let output = rows(&table(&[row(
            "  Kontrola pilných vět",
            "Fiala.Balík",
            "1,0",
            "2,0",
            "msstore",
        )]))
        .unwrap();
        let parsed = cells(&output);
        assert_eq!(parsed[0][0], "Kontrola pilných vět");
        assert_eq!(parsed[0][1], "Fiala.Balík");
        assert_eq!(parsed[0][4], "msstore");
    }

    #[test]
    fn unpaired_surrogates_answer_no_verdict() {
        assert!(rows(&[0xD800, 0x0041]).is_none());
        let mut trailing = units_of("AB");
        trailing.push(0xDC00);
        assert!(rows(&trailing).is_none());
        // A paired surrogate is a character the caller can keep.
        let mut paired = units_of("  A");
        paired.extend_from_slice(&[0xD83D, 0xDE00]);
        assert!(surrogates_are_paired(&paired));
        assert!(rows(&table(&[row("  A\u{1F600}", "A", "1.0", "1.1", "winget")])).is_some());
    }
}
