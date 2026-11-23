//! The `powercfg /aliases` table, answered without a child process.
//!
//! `powercfg /aliases` prints `GUID  SYMBOL` rows for the alias names every
//! other powercfg invocation accepts (`SCHEME_BALANCED`, `SUB_PROCESSOR`,
//! `VIDEOIDLE`, ...). Those symbols are not stored as names anywhere: the
//! registry keys under `Control\Power\PowerSettings` are keyed by GUID and
//! carry only localized `FriendlyName` values, so the alias column is the
//! table compiled into powercfg itself. Reproducing it here is therefore a
//! data port, not a re-implementation of a system service, and the pairing is
//! proven row by row against the live tool in
//! `devtools/probe-power-alias-native.ps1`.
//!
//! The rows are kept in the shape the tool prints them: the symbol, a tab,
//! and the GUID in lowercase with hyphens and no braces, so `Guid.TryParse`
//! in the managed caller behaves exactly as it did with the parsed tool text.
//! Symbols not in this table resolve to no entry, which is what the managed
//! caller treats as "the core could not answer" and falls back to the tool.

/// One alias symbol and the GUID it names, ordered by symbol.
pub const ALIASES: [(&str, &str); 33] = [
    ("ADAPTBRIGHT", "fbd9aa66-9553-4097-ba44-ed6e9d65eab8"),
    ("ASPM", "ee12f906-d277-404b-b6da-e5fa1a576df5"),
    ("BATACTIONCRIT", "637ea02f-bbcb-4015-8e2c-a1c7b9c0b546"),
    ("BATACTIONLOW", "d8742dcb-3e6a-4b3c-b3fe-374623cdcf06"),
    ("BATFLAGSCRIT", "5dbb7c9f-38e9-40d2-9749-4f8a0e9f640f"),
    ("BATFLAGSLOW", "bcded951-187b-4d05-bccc-f7e51960c258"),
    ("BATLEVELCRIT", "9a66d8d7-4ff7-4ef9-b5a2-5a326ca2a469"),
    ("BATLEVELLOW", "8183ba9a-e910-48da-8769-14ae6dc1170a"),
    ("DISKIDLE", "6738e2c4-e8a5-4a42-b16a-e040e769756e"),
    ("HIBERNATEIDLE", "9d7815a6-7ee4-497e-8888-515a05f02364"),
    ("HYBRIDSLEEP", "94ac6d29-73ce-41a6-809f-6363ba21b47e"),
    ("PROCTHROTTLEMAX", "bc5038f7-23e0-4960-96da-33abaf5935ec"),
    ("PROCTHROTTLEMIN", "893dee8e-2bef-41e0-89c6-b55d0929964c"),
    ("RTCWAKE", "bd3b718a-0680-4d9d-8ab2-e1d2b4ac806d"),
    ("SCHEME_BALANCED", "381b4222-f694-41f0-9685-ff5bb260df2e"),
    ("SCHEME_MAX", "a1841308-3541-4fab-bc81-f71556f20b4a"),
    ("SCHEME_MIN", "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"),
    ("STANDBYIDLE", "29f6c1db-86da-48c5-9fdb-f2b67b1f44da"),
    ("SUB_BATTERY", "e73a048d-bf27-4f12-9731-8b2076e8891f"),
    ("SUB_BUTTONS", "4f971e89-eebd-4455-a8de-9e59040e7347"),
    ("SUB_DISK", "0012ee47-9041-4b5d-9b77-535fba8b1442"),
    ("SUB_GRAPHICS", "5fb4938d-1ee8-4b0f-9a3c-5036b0ab995c"),
    ("SUB_INTSTEER", "48672f38-7a9a-4bb2-8bf8-3d85be19de4e"),
    ("SUB_IR", "2e601130-5351-4d9d-8e04-252966bad054"),
    ("SUB_NONE", "fea3413e-7e05-4911-9a71-700331f1c294"),
    ("SUB_PCIEXPRESS", "501a4d13-42af-4429-9fd1-a8218c268e20"),
    ("SUB_PRESENCE", "8619b916-e004-4dd8-9b66-dae86f806698"),
    ("SUB_PROCESSOR", "54533251-82be-4824-96c1-47b60b740d00"),
    ("SUB_SLEEP", "238c9fa8-0aad-41ed-83f4-97be242c8f20"),
    ("SUB_VIDEO", "7516b95f-f776-4464-8c53-06167f40cc99"),
    ("UIBUTTON_ACTION", "a7066653-8d6c-40a8-910e-a1f54b84c7e5"),
    ("VIDEOIDLE", "3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e"),
    ("VIDEONORMALLEVEL", "aded5e82-b909-4619-9949-f5d71dac0bcb"),
];

/// The whole table as `SYMBOL\tguid\n` rows, ordered by symbol.
pub fn rows() -> String {
    let mut text = String::with_capacity(ALIASES.len() * 56);
    for (symbol, guid) in ALIASES {
        text.push_str(symbol);
        text.push('\t');
        text.push_str(guid);
        text.push('\n');
    }
    text
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn table_is_ordered_by_symbol() {
        for pair in ALIASES.windows(2) {
            assert!(pair[0].0 < pair[1].0, "{} follows {}", pair[1].0, pair[0].0);
        }
    }

    #[test]
    fn every_guid_is_the_tool_shape() {
        for (symbol, guid) in ALIASES {
            assert_eq!(guid.len(), 36, "{symbol}");
            assert!(
                guid.chars()
                    .all(|c| c.is_ascii_digit() || ('a'..='f').contains(&c) || c == '-'),
                "{symbol} is not lowercase hyphenated"
            );
            assert_eq!(guid.char_indices().nth(36), None, "{symbol}");
        }
    }

    #[test]
    fn the_symbols_the_app_resolves_have_exactly_one_row() {
        for symbol in [
            "SCHEME_BALANCED",
            "SCHEME_MAX",
            "SCHEME_MIN",
            "SUB_DISK",
            "SUB_VIDEO",
            "SUB_SLEEP",
            "SUB_PROCESSOR",
            "SUB_BATTERY",
            "DISKIDLE",
            "VIDEOIDLE",
            "STANDBYIDLE",
            "HIBERNATEIDLE",
            "PROCTHROTTLEMAX",
            "PROCTHROTTLEMIN",
        ] {
            let rows = ALIASES.iter().filter(|row| row.0 == symbol).count();
            assert_eq!(rows, 1, "{symbol}");
        }
        // `SCHEME_CURRENT` means something to powercfg but is not one of the
        // alias rows it prints, so it must stay absent rather than be invented.
        assert!(!ALIASES.iter().any(|row| row.0 == "SCHEME_CURRENT"));
    }

    #[test]
    fn rows_have_one_row_per_alias() {
        let text = rows();
        assert_eq!(text.matches('\n').count(), ALIASES.len());
        assert!(!text.contains('\r'));
        assert!(text.starts_with("ADAPTBRIGHT\tfbd9aa66-9553-4097-ba44-ed6e9d65eab8\n"));
    }
}
