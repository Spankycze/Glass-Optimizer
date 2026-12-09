use super::cells::{clean, join_cells};
use super::queries::{state, wide_null_terminated, wql_literal};
use super::{net_adapter_cim_tsv, nic_advanced_properties_tsv, nic_link_settings_tsv};
use super::{nic_media_connect_state, READ_UNAVAILABLE};

/// The control character the managed side splits one TSV cell on.
const CELL_SEPARATOR: char = '\u{1f}';

#[test]
fn stored_separators_are_folded_out_of_cells() {
    assert_eq!(clean("plain"), "plain");
    assert_eq!(
        clean("MS_Implat\tAnt\ro\nnet\u{1f}x"),
        "MS_Implat Ant o net x"
    );
}

#[test]
fn joined_cells_keep_the_cell_count_the_managed_side_splits() {
    assert_eq!(join_cells(&[]), "");
    assert_eq!(join_cells(&["one".to_string()]), "one");
    let joined = join_cells(&["a\tb".to_string(), "c\u{1f}d".to_string(), String::new()]);
    assert_eq!(joined, format!("a b{CELL_SEPARATOR}c d{CELL_SEPARATOR}"));
    assert_eq!(joined.split(CELL_SEPARATOR).count(), 3);
}

#[test]
fn wql_literal_escapes_quotes_and_refuses_unqueryable_names() {
    assert_eq!(wql_literal("Ethernet").as_deref(), Some("'Ethernet'"));
    assert_eq!(wql_literal("O'Brien").as_deref(), Some("'O''Brien'"));
    let too_long = "a".repeat(1025);
    for value in [String::new(), too_long, "nic\u{1f}name".to_string()] {
        assert_eq!(wql_literal(&value), None, "{value:?}");
    }
}

#[test]
fn adapter_readers_refuse_a_name_that_cannot_be_queried() {
    // Every adapter reader escapes its name before it opens the namespace, so an
    // unusable name answers without COM and the caller keeps its previous value.
    assert_eq!(nic_media_connect_state(""), READ_UNAVAILABLE);
    assert_eq!(nic_media_connect_state("nic\tname"), READ_UNAVAILABLE);
    assert_eq!(nic_link_settings_tsv(""), None);
    assert_eq!(nic_advanced_properties_tsv("nic\nname"), None);
    assert_eq!(net_adapter_cim_tsv("", "Ethernet"), None);
    assert_eq!(net_adapter_cim_tsv("Ethernet", ""), None);
}

#[test]
fn state_codes_keep_unknown_apart_from_off() {
    assert_eq!(state(Some(true)), 1);
    assert_eq!(state(Some(false)), 0);
    assert_eq!(state(None), -1);
}

#[test]
fn query_text_is_wide_terminated_exactly_once() {
    // Every query and property name crosses the COM boundary as null-terminated
    // UTF-16; an empty name is still the single terminator, not an empty buffer.
    assert_eq!(wide_null_terminated(""), vec![0]);
    let query = wide_null_terminated("SELECT * FROM Win32_NetworkAdapter");
    assert_eq!(query.last().copied(), Some(0));
    assert_eq!(query.len(), "SELECT * FROM Win32_NetworkAdapter".len() + 1);
    let units = wide_null_terminated("Teplota °C");
    assert_eq!(units.len(), "Teplota °C".encode_utf16().count() + 1);
    assert_eq!(units.last().copied(), Some(0));
    assert!(!units[..units.len() - 1].contains(&0));
}
