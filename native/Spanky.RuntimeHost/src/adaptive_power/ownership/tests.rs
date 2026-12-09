use super::restore::{decide_restore, restore_scheme_id, RestoreDecision};
use super::state::{
    back_on_plan_base, is_manual_override, is_manual_override_with_base, is_suppressed_released,
};
use crate::adaptive_power_types::OwnershipRecord;

fn row(original: i32, applied: i32, managed: bool, suppressed: bool) -> OwnershipRecord {
    OwnershipRecord {
        guid: String::new(),
        setting: String::new(),
        original,
        applied,
        managed,
        suppressed,
    }
}

#[test]
fn returning_to_plan_base_is_not_a_manual_override() {
    // Živý tvar deníku: základ plánu 100, AI aplikovala 25. Guard při
    // startu či přihlášení vrací 100 zpět – to není uživatel.
    let recorded = row(100, 25, true, false);
    assert!(back_on_plan_base(100, &recorded));
    assert!(!is_manual_override(100, &recorded, false));
    assert!(!is_manual_override(25, &recorded, false));
    assert!(is_manual_override(50, &recorded, false));
}

#[test]
fn automatic_epp_never_reports_manual_override() {
    let recorded = row(20, 26, true, false);
    assert!(is_manual_override(50, &recorded, false));
    assert!(!is_manual_override(50, &recorded, true));
}

#[test]
fn base_equal_to_applied_value_cannot_disguise_a_foreign_write() {
    // Když se základ a zápis AI rovnají, „návrat na základ“ nedává smysl:
    // cizí hodnota musí zůstat rozpoznána jako zásah.
    let recorded = row(20, 20, true, false);
    assert!(!back_on_plan_base(20, &recorded));
    assert!(is_manual_override(35, &recorded, false));
}

#[test]
fn restore_decision_covers_every_live_journal_shape() {
    // Živé tvary z `ai-power-ownership.json`: návrat na základ, cizí
    // hodnota a stav po AI zápisu, který se musí skutečně zapsat zpět.
    assert_eq!(
        decide_restore(100, &row(100, 25, true, false)),
        RestoreDecision::Release
    );
    assert_eq!(
        decide_restore(50, &row(100, 25, true, false)),
        RestoreDecision::Suppress
    );
    assert_eq!(
        decide_restore(25, &row(100, 25, true, false)),
        RestoreDecision::WriteOriginal
    );
}

#[test]
fn restored_scheme_id_matches_the_active_scheme_text() {
    // Sada pro opětovnou aktivaci se porovnává s `active.to_string()`, takže
    // musí z kanonického tvaru vyjít i základ zapsaný velkými písmeny.
    let upper = "0EDF4E96-2DF5-46E6-843D-ACA5B93E0861";
    let parsed = restore_scheme_id(upper).expect("velké písmeny zůstává GUID");
    assert_eq!(parsed.to_string(), upper.to_lowercase());
    // Tvar s kulatými závorkami, jak tiskne `powercfg`, nelze použít; řádek
    // musí zůstat nedotčený a musí o něm být záznam, ne tichá ztráta.
    assert!(restore_scheme_id(&format!("{{{upper}}}")).is_none());
}

#[test]
fn suppressed_setting_releases_on_original_or_canonical_plan_base_only() {
    // Živý tvar po upgrade 17.271 -> 17.272:
    // CPMINCORES měl Original=100, Applied=100, Suppressed=true; nový základ Zen 2 je 50.
    let core_min = row(100, 100, false, true);
    assert!(is_suppressed_released(100, &core_min, Some(50)));
    assert!(is_suppressed_released(50, &core_min, Some(50)));
    assert!(!is_suppressed_released(77, &core_min, Some(50)));

    // PERFINCTHRESHOLD: Original=12, Applied=10, nový základ 20.
    let inc = row(12, 10, false, true);
    assert!(is_suppressed_released(20, &inc, Some(20)));
    assert!(!is_suppressed_released(45, &inc, Some(20)));

    // Při aktivním řízení nesmí upgrade na kanonický základ spustit falešné potlačení,
    // zatímco ruční hodnota uživatele ano.
    let active_inc = row(12, 10, true, false);
    assert!(!is_manual_override_with_base(20, &active_inc, false, Some(20)));
    assert!(is_manual_override_with_base(45, &active_inc, false, Some(20)));
}
