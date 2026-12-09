//! Focused tests for the fan-agent tray surface.
//!
//! The tray itself talks to the shell, GDI and the message loop, so the tests
//! pin the parts the recent commits touched: the tooltip text and its AI marker,
//! the fan and temperature rendering, the shell tooltip clip, the hover popup
//! placement and reposition rules, the shell popup messages, the menu command
//! lookup and the click queue window.

use super::hover::*;
use super::messages::*;
use super::model::*;
use super::visuals::*;

fn update_with(rpms: [i32; 4]) -> TrayUpdate {
    TrayUpdate {
        rpms,
        ..Default::default()
    }
}

fn rect(left: i32, top: i32, right: i32, bottom: i32) -> Rect {
    Rect {
        left,
        top,
        right,
        bottom,
    }
}

#[test]
fn a_tooltip_names_the_ai_score_only_above_the_threshold() {
    let mut update = update_with([1200, 1350, -1, -1]);
    update.ai_enabled = true;
    assert!(build_tooltip(&update).ends_with(" • AI AUTO"));

    update.ai_anomaly_score = Some(55);
    assert!(build_tooltip(&update).ends_with(" • AI 55"));
    update.ai_anomaly_score = Some(54);
    assert!(build_tooltip(&update).ends_with(" • AI AUTO"));

    update.ai_enabled = false;
    update.ai_anomaly_score = Some(99);
    assert!(!build_tooltip(&update).contains("AI"));
}

#[test]
fn a_tooltip_marks_auto65_and_a_game_and_reads_the_temperature() {
    let mut update = update_with([-1, -1, -1, -1]);
    assert_eq!(build_tooltip(&update), "CPU —°C • RPM — • Balanced");

    update.cpu_temp_c = Some(61.0);
    update.profile.cpu_temp_target_enabled = true;
    update.game_active = true;
    let tooltip = build_tooltip(&update);
    assert!(tooltip.starts_with("CPU 61°C • RPM — • AUTO65 • DIABLO PERF"));
    assert!(!tooltip.contains("Balanced"));
}

#[test]
fn fan_text_reports_idle_unknown_and_active_rotations() {
    assert_eq!(format_fan_rpms([-1; 4]), "RPM —");
    assert_eq!(format_fan_rpms([0, 0, 0, 0]), "RPM 0");
    assert_eq!(format_fan_rpms([100, 100, 0, 0]), "RPM 0");
    assert_eq!(format_fan_rpms([1200, 1350, -1, -1]), "Fan 1200/1350 RPM");
}

#[test]
fn a_shell_tooltip_stops_at_127_utf16_units() {
    assert_eq!(clip_shell_tooltip(&"a".repeat(130)).len(), 127);
    let emoji = "😀".repeat(70);
    let clipped = clip_shell_tooltip(&emoji);
    assert_eq!(clipped.chars().count(), 63);
    assert_eq!(clipped.encode_utf16().count(), 126);
}

#[test]
fn a_hover_popup_sits_below_an_anchor_at_the_top_edge() {
    let placement =
        calculate_hover_position(rect(100, 0, 140, 20), rect(0, 30, 1920, 1080), 480, 220);
    assert_eq!(placement, (5, 35));
}

#[test]
fn a_hover_popup_sits_beside_an_anchor_outside_the_work_area() {
    let work = rect(0, 0, 1920, 1080);
    assert_eq!(
        calculate_hover_position(rect(1950, 500, 1990, 520), work, 480, 220),
        (1435, 400)
    );
    assert_eq!(
        calculate_hover_position(rect(-200, 500, -160, 520), work, 480, 220),
        (5, 400)
    );
}

#[test]
fn a_hover_popup_above_the_anchor_flips_when_it_would_leave_the_work_area() {
    let work = rect(0, 0, 1920, 1080);
    assert_eq!(
        calculate_hover_position(rect(900, 900, 940, 920), work, 480, 220),
        (680, 670)
    );
    assert_eq!(
        calculate_hover_position(rect(900, 0, 940, 18), work, 480, 220),
        (680, 28)
    );
}

#[test]
fn a_hover_popup_shrinks_to_a_small_work_area_and_clamps_its_dpi() {
    assert_eq!(calculate_hover_size(96, 1920, 1080), (480, 220));
    assert_eq!(calculate_hover_size(288, 1920, 1080), (1440, 660));
    assert_eq!(calculate_hover_size(48, 1920, 1080), (480, 220));
    assert_eq!(calculate_hover_size(96, 200, 100), (190, 87));
}

#[test]
fn a_reposition_follows_display_and_dpi_changes_only() {
    assert!(needs_hover_reposition(WM_DISPLAYCHANGE));
    assert!(needs_hover_reposition(WM_SETTINGCHANGE));
    assert!(needs_hover_reposition(WM_DPICHANGED));
    assert!(!needs_hover_reposition(WM_MOUSEMOVE));
    assert!(!needs_hover_reposition(WM_PAINT));
}

#[test]
fn the_shell_popup_messages_are_wm_user_plus_six_and_seven() {
    assert_eq!(NIN_POPUPOPEN, 0x0400 + 6);
    assert_eq!(NIN_POPUPCLOSE, 0x0400 + 7);
    assert_eq!(NIN_POPUPCLOSE - NIN_POPUPOPEN, 1);
}

#[test]
fn every_menu_command_maps_to_its_action() {
    assert_eq!(menu_command(CMD_AUTO65), Some(TrayCommand::ToggleAuto65));
    assert_eq!(menu_command(CMD_700), Some(TrayCommand::FixedRpm(700)));
    assert_eq!(menu_command(CMD_1100), Some(TrayCommand::FixedRpm(1100)));
    assert_eq!(menu_command(CMD_1620), Some(TrayCommand::FixedRpm(1620)));
    assert_eq!(menu_command(CMD_2100), Some(TrayCommand::FixedRpm(2100)));
    assert_eq!(menu_command(CMD_OPEN_FANS), Some(TrayCommand::OpenFans));
    assert_eq!(menu_command(CMD_RESTART), Some(TrayCommand::RestartAgent));
    assert_eq!(menu_command(9999), None);
}

#[test]
fn a_click_is_queued_unless_it_lands_inside_the_double_click_window() {
    assert!(should_queue_open_click(None, 1000, 500));
    assert!(!should_queue_open_click(Some(1000), 1100, 500));
    assert!(should_queue_open_click(Some(1000), 1500, 500));
    assert!(should_queue_open_click(Some(1000), 1600, 500));
    // An impossible interval falls back to the 500 ms window.
    assert!(!should_queue_open_click(Some(1000), 1100, 0));
    assert!(should_queue_open_click(Some(1000), 1500, 60_000));
}

#[test]
fn a_hover_accent_follows_the_fan_state() {
    assert_eq!(hover_status_accent(FanTrayState::Ok), rgb(94, 181, 255));
    assert_eq!(
        hover_status_accent(FanTrayState::Warning),
        rgb(248, 192, 96)
    );
    assert_eq!(hover_status_accent(FanTrayState::Error), rgb(251, 130, 133));
    assert_eq!(rgb(94, 181, 255), 0x00FF_B55E);
}

#[test]
fn fan_rpm_text_parses_back_and_rejects_impossible_values() {
    assert_eq!(
        parse_fan_rpm_values("Fan 1200/1350 RPM"),
        Some(vec!["1200", "1350"])
    );
    assert_eq!(parse_fan_rpm_values("fan 1200 RPM"), Some(vec!["1200"]));
    assert_eq!(parse_fan_rpm_values("Fan 1200/ RPM"), Some(vec!["1200"]));
    assert_eq!(parse_fan_rpm_values("Fan 100 RPM"), None);
    assert_eq!(parse_fan_rpm_values("Fan 1200 1350 RPM"), None);
    assert_eq!(parse_fan_rpm_values("Fan 1/2/3/4/5 RPM"), None);
    assert_eq!(parse_fan_rpm_values("1200 RPM"), None);
}

#[test]
fn a_cpu_tray_value_drops_the_label_and_the_missing_placeholder() {
    assert_eq!(format_cpu_tray_value(Some("CPU 61°C")), "61°C");
    assert_eq!(format_cpu_tray_value(Some("  cpu  48°C ")), "48°C");
    assert_eq!(format_cpu_tray_value(Some("—°C")), "—");
    assert_eq!(format_cpu_tray_value(Some("   ")), "—");
    assert_eq!(format_cpu_tray_value(None), "—");
}

#[test]
fn the_tray_icon_grows_with_the_dpi_and_stays_within_its_bounds() {
    assert_eq!(select_tray_icon_size(96), 16);
    assert_eq!(select_tray_icon_size(144), 24);
    assert_eq!(select_tray_icon_size(288), 48);
    assert_eq!(select_tray_icon_size(0), 16);
    assert_eq!(select_tray_icon_size(u32::MAX), 48);
}

#[test]
fn hover_extent_and_radius_scale_from_the_design_width() {
    assert_eq!(
        hover_work_extent(Rect {
            left: 0,
            top: 0,
            right: 1920,
            bottom: 1040
        }),
        (1920, 1040)
    );
    // Inverted or empty rects never answer a non-positive extent.
    assert_eq!(
        hover_work_extent(Rect {
            left: 100,
            top: 100,
            right: 100,
            bottom: 100
        }),
        (1, 1)
    );

    // 18 px at the 480 px design width, floored at 4 px for tiny popups.
    assert_eq!(hover_corner_radius(480), 18);
    assert_eq!(hover_corner_radius(960), 36);
    assert_eq!(hover_corner_radius(80), 4);
}
