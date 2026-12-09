//! Coverage for the `power.rs` paths the recent commits touched: the HRESULT
//! contracts of the active-scheme and AC-value readers, the "empty enumeration
//! is a failed enumeration" guard behind `has_power_scheme`, the unknown
//! battery flag and the workload ordinals the exports carry.

use crate::adaptive_power_types::PowerGuid;

use super::device::battery_presence;
use super::scheme::{ac_read_outcome, active_scheme_value, scheme_list_contains};
use super::types::{source_code, AiCpuLoadSource, AiWorkloadClass};

const FILE_NOT_FOUND: i32 = 0x8007_0002_u32 as i32;
const ACCESS_DENIED: i32 = 0x8007_0005_u32 as i32;
const NOT_FOUND: i32 = 0x8007_0490_u32 as i32;

fn guid(text: &str) -> PowerGuid {
    PowerGuid::parse(text).expect("platný power GUID")
}

#[test]
fn ac_read_treats_only_the_two_not_found_codes_as_absence() {
    // Nula je úspěch a nese efektivní AC index, ne verdikt.
    assert_eq!(ac_read_outcome(0, 42).expect("čtení"), Some(42));
    assert_eq!(ac_read_outcome(FILE_NOT_FOUND, 0).expect("absence"), None);
    assert_eq!(ac_read_outcome(NOT_FOUND, 0).expect("absence"), None);
    // Zamítnuté čtení se nesmí tvářit jako chybějící nastavení.
    let denied = ac_read_outcome(ACCESS_DENIED, 0).expect_err("odmítnuté čtení");
    assert!(
        denied.to_string().contains(&ACCESS_DENIED.to_string()),
        "{denied}"
    );
    assert!(ac_read_outcome(1, 0).is_err(), "holý verdikt 1 není úspěch");
}

#[test]
fn an_active_scheme_answers_with_the_guid_on_zero_and_an_error_otherwise() {
    let scheme = guid("381b4222-f694-41f0-9685-ff5bb260df2e");
    assert_eq!(
        active_scheme_value(0, scheme).expect("aktivní plán"),
        Some(scheme)
    );
    let denied = active_scheme_value(ACCESS_DENIED, scheme).expect_err("HRESULT");
    assert!(
        denied.to_string().contains(&ACCESS_DENIED.to_string()),
        "{denied}"
    );
}

#[test]
fn an_empty_scheme_list_is_a_failed_enumeration_not_a_deleted_plan() {
    let balanced = guid("381b4222-f694-41f0-9685-ff5bb260df2e");
    let high = guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    // PowerEnumerate nevypíše prázdný seznam; prázdný text je selhání výčtu.
    assert!(scheme_list_contains("", &balanced).is_err());
    assert!(scheme_list_contains(" \r\n\t ", &balanced).is_err());

    let listed = "381b4222-f694-41f0-9685-ff5bb260df2e\tRovnováha\r\n\
                  8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c\tVysoký výkon\r\n";
    assert!(scheme_list_contains(listed, &balanced).expect("výčet"));
    assert!(scheme_list_contains(listed, &high).expect("výčet"));
    let unknown = guid("a1841308-3541-4fab-bc81-f71556f20b4a");
    assert!(!scheme_list_contains(listed, &unknown).expect("výčet"));
    // Nečitelný řádek je přeskočen, ne důvod k chybě celého výčtu.
    let malformed = "not-a-guid\tRozbitý\r\n381b4222-f694-41f0-9685-ff5bb260df2e\tRovnováha\r\n";
    assert!(scheme_list_contains(malformed, &balanced).expect("výčet"));
}

#[test]
fn an_unreadable_or_unknown_battery_status_is_not_a_desktop_verdict() {
    // Oba případy dřív znamenaly "desktop" a na notebooku zvolily špatný profil.
    assert!(battery_presence(0, 0).is_err());
    assert!(battery_presence(1, 255).is_err());
    assert!(battery_presence(7, 1).is_err());
    assert!(!battery_presence(1, 128).expect("desktop"));
    assert!(battery_presence(1, 1).expect("notebook"));
}

#[test]
fn workload_ordinals_and_names_round_trip_through_the_export_table() {
    for class in [
        AiWorkloadClass::Unknown,
        AiWorkloadClass::Idle,
        AiWorkloadClass::Background,
        AiWorkloadClass::Interactive,
        AiWorkloadClass::Game,
    ] {
        assert_eq!(AiWorkloadClass::from_ordinal(class.ordinal()), Some(class));
    }
    // Stejné názvy jdou do logu i do stabilizeru.
    assert_eq!(AiWorkloadClass::Game.name(), "Game");
    assert_eq!(AiWorkloadClass::from_ordinal(5), None);
    assert_eq!(AiWorkloadClass::from_ordinal(-1), None);
}

#[test]
fn cpu_load_sources_keep_the_abi_codes_the_export_returns() {
    assert_eq!(source_code(AiCpuLoadSource::Unknown), 0);
    assert_eq!(source_code(AiCpuLoadSource::Hardware), 1);
    assert_eq!(source_code(AiCpuLoadSource::NativeProcesses), 2);
}
