use super::*;

use super::hover_layout::calculate_hover_position;
use super::tooltip::{locale_string, locale_text};
use super::win32::{Rect, NIN_POPUPCLOSE, NIN_POPUPOPEN, WM_MOUSEMOVE};
use windows::Win32::Globalization::LOCALE_SDECIMAL;

fn tooltip_for(update: TrayUpdate) -> String {
    build_tooltip(&update)
}

#[test]
fn tooltip_reports_anomaly_score_only_from_the_sixty_threshold() {
    // 34c04b7: skóre se do tooltipu dostane jen od 55, pod ním zůstává AI AUTO.
    let update = TrayUpdate {
        ai_enabled: true,
        ai_anomaly_score: Some(55),
        ..TrayUpdate::default()
    };
    assert!(tooltip_for(update).ends_with(" • AI 55"));
    let update = TrayUpdate {
        ai_enabled: true,
        ai_anomaly_score: Some(54),
        ..TrayUpdate::default()
    };
    assert!(tooltip_for(update).ends_with(" • AI AUTO"));
    let update = TrayUpdate {
        ai_enabled: true,
        ..TrayUpdate::default()
    };
    assert!(tooltip_for(update).ends_with(" • AI AUTO"));
    let update = TrayUpdate {
        ai_enabled: false,
        ai_anomaly_score: Some(90),
        ..TrayUpdate::default()
    };
    assert!(!tooltip_for(update).contains("AI"));
}

#[test]
fn hover_popup_flips_below_anchor_at_the_top_of_the_work_area() {
    // 02bdaa6 sloučil obě větve: popup nad ikonou by utekl nad plochu, takže
    // se kreslí pod ni a drží se uvnitř pracovní plochy.
    let work = Rect {
        left: 0,
        top: 0,
        right: 1920,
        bottom: 1040,
    };
    let anchor = Rect {
        left: 800,
        top: 100,
        right: 900,
        bottom: 120,
    };
    assert_eq!(calculate_hover_position(anchor, work, 480, 220), (610, 130));
    let above_work = Rect {
        left: 800,
        top: -200,
        right: 900,
        bottom: -180,
    };
    // Kotva nad plochou: popup se posune pod ni a clamp ho vrátí na horní okraj.
    assert_eq!(
        calculate_hover_position(above_work, work, 480, 220),
        (610, 5)
    );
}

#[test]
fn hover_popup_stays_above_anchor_when_there_is_room() {
    let work = Rect {
        left: 0,
        top: 0,
        right: 1920,
        bottom: 1040,
    };
    let anchor = Rect {
        left: 800,
        top: 600,
        right: 900,
        bottom: 620,
    };
    assert_eq!(calculate_hover_position(anchor, work, 480, 220), (610, 370));
}

#[test]
fn shell_popup_notifications_use_wm_user_offsets() {
    // 5a0f38a: shellapi.h posílá NIN_POPUPOPEN/CLOSE jako WM_USER + 6/+7;
    // hodnoty 0x0404/0x0405 nikdy nedorazily a popup se nezavíral.
    assert_eq!(NIN_POPUPOPEN, 0x0400 + 6);
    assert_eq!(NIN_POPUPCLOSE, 0x0400 + 7);
    assert_ne!(NIN_POPUPCLOSE, WM_MOUSEMOVE);
}

#[test]
fn locale_separator_is_truncated_to_a_single_nul_terminated_value() {
    // 02bdaa6: neúspěšné čtení lokality buffer vyčistí místo truncate(0),
    // platná odpověď zůstane ukončená právě jednou nulou bez zbytku.
    let decimal = locale_text(LOCALE_SDECIMAL);
    assert!(!decimal.is_empty());
    assert_eq!(
        decimal.iter().position(|&unit| unit == 0),
        Some(decimal.len() - 1)
    );
    assert!(!locale_string(LOCALE_SDECIMAL, "").is_empty());
}
