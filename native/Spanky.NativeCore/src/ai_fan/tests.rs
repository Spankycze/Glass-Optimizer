use super::part1::*;
use super::part2::*;

use super::*;

#[test]
fn a_first_write_takes_the_clamped_request_and_an_equal_request_keeps_the_current() {
    assert_eq!(
        fan_target_stabilize(-1, 1800, 60.0, 60.0, 0.0, 90.0, WORKLOAD_INTERACTIVE),
        1800
    );
    assert_eq!(
        fan_target_stabilize(-1, 5000, 60.0, 60.0, 0.0, 90.0, WORKLOAD_INTERACTIVE),
        2100
    );
    assert_eq!(
        fan_target_stabilize(1800, 1800, 60.0, 60.0, 0.0, 90.0, WORKLOAD_INTERACTIVE),
        1800
    );
}

#[test]
fn an_emergency_increase_is_never_rate_limited_but_a_decrease_still_is() {
    assert_eq!(
        fan_target_stabilize(1620, 2100, 82.0, 60.0, 0.0, 10.0, WORKLOAD_IDLE),
        2100
    );
    assert_eq!(
        fan_target_stabilize(1620, 2100, 60.0, 84.0, 0.0, 10.0, WORKLOAD_IDLE),
        2100
    );
    assert_eq!(
        fan_target_stabilize(1620, 2100, 60.0, 60.0, 90.0, 10.0, WORKLOAD_IDLE),
        2100
    );
    assert_eq!(
        fan_target_stabilize(1900, 1620, 82.0, 60.0, 0.0, 90.0, WORKLOAD_IDLE),
        1825
    );
    assert_eq!(
        fan_target_stabilize(1900, 1620, f64::NAN, 60.0, 0.0, 90.0, WORKLOAD_IDLE),
        1710
    );
}

#[test]
fn the_upward_step_follows_the_confidence() {
    assert_eq!(
        fan_target_stabilize(1620, 2100, 60.0, 60.0, 0.0, 44.0, WORKLOAD_IDLE),
        1720
    );
    assert_eq!(
        fan_target_stabilize(1620, 2100, 60.0, 60.0, 0.0, 69.0, WORKLOAD_IDLE),
        1780
    );
    assert_eq!(
        fan_target_stabilize(1620, 2100, 60.0, 60.0, 0.0, 70.0, WORKLOAD_IDLE),
        1860
    );
}

#[test]
fn the_downward_step_follows_the_workload_and_is_capped_while_warm() {
    assert_eq!(
        fan_target_stabilize(2100, 1620, 60.0, 60.0, 0.0, 90.0, WORKLOAD_GAME),
        2010
    );
    assert_eq!(
        fan_target_stabilize(2100, 1620, 60.0, 60.0, 0.0, 90.0, WORKLOAD_INTERACTIVE),
        1990
    );
    assert_eq!(
        fan_target_stabilize(2100, 1620, 60.0, 60.0, 0.0, 90.0, WORKLOAD_IDLE),
        1910
    );
    assert_eq!(
        fan_target_stabilize(2100, 1620, 60.0, 60.0, 0.0, 90.0, 99),
        1980
    );
    assert_eq!(
        fan_target_stabilize(2100, 1620, 70.0, 60.0, 0.0, 90.0, WORKLOAD_IDLE),
        2025
    );
    assert_eq!(
        fan_target_stabilize(2100, 1620, 60.0, 60.0, 60.0, 90.0, WORKLOAD_IDLE),
        2025
    );
}

#[test]
fn a_band_answers_the_first_reached_threshold() {
    assert_eq!(band_bias(1.2, TREND_BANDS), 220);
    assert_eq!(band_bias(0.55, TREND_BANDS), 140);
    assert_eq!(band_bias(0.3, TREND_BANDS), 75);
    assert_eq!(band_bias(0.1, TREND_BANDS), 0);
    assert_eq!(band_bias(f64::NAN, TREND_BANDS), 0);
}

#[test]
fn heat_sums_the_trend_the_temperature_and_the_forecast() {
    assert_eq!(thermal_bias(78.0, 70.0, 1.0), 220 + 220 + 180);
    assert_eq!(thermal_bias(68.0, 63.0, 0.25), 60 + 50 + 75);
    assert_eq!(thermal_bias(50.0, 50.0, 0.0), 0);
}

#[test]
fn an_idle_machine_earns_no_load_bias_and_a_background_one_earns_a_third() {
    assert_eq!(load_bias(90.0, WORKLOAD_IDLE), 0);
    assert_eq!(load_bias(90.0, WORKLOAD_BACKGROUND), 35);
    assert_eq!(load_bias(90.0, WORKLOAD_INTERACTIVE), 100);
    assert_eq!(load_bias(50.0, WORKLOAD_BACKGROUND), 18);
    assert_eq!(load_bias(10.0, WORKLOAD_INTERACTIVE), 0);
}

#[test]
fn a_game_phase_answers_its_own_bonus() {
    assert_eq!(game_bias(1), 100);
    assert_eq!(game_bias(2), 50);
    assert_eq!(game_bias(0), 0);
    assert_eq!(game_bias(3), 0);
}

#[test]
fn low_confidence_scales_the_bias_back_instead_of_dropping_it() {
    assert_eq!(scale_by_confidence(200, 44.0), 90);
    assert_eq!(scale_by_confidence(200, 69.0), 150);
    assert_eq!(scale_by_confidence(200, 70.0), 200);
    assert_eq!(scale_by_confidence(200, 100.0), 200);
    assert_eq!(scale_by_confidence(200, f64::NAN), 200);
}

#[test]
fn a_cool_machine_that_is_cooling_down_earns_a_credit() {
    assert_eq!(cooling_credit(58.0, 58.5, -0.35, 29.0), -75);
    assert_eq!(cooling_credit(58.5, 58.5, -0.35, 29.0), 0);
    assert_eq!(cooling_credit(58.0, 59.0, -0.35, 29.0), 0);
    assert_eq!(cooling_credit(58.0, 58.5, -0.3, 29.0), 0);
    assert_eq!(cooling_credit(58.0, 58.5, -0.35, 30.0), 0);
}

#[test]
fn a_hot_confident_reading_saturates_at_the_ceiling() {
    assert_eq!(
        fan_bias(
            78.0,
            70.0,
            85.0,
            70.0,
            1.0,
            75.0,
            1,
            100.0,
            WORKLOAD_INTERACTIVE
        ),
        520
    );
}

#[test]
fn a_calm_reading_costs_the_cooling_credit_and_nothing_else() {
    assert_eq!(
        fan_bias(
            55.0,
            55.0,
            10.0,
            10.0,
            -0.5,
            5.0,
            0,
            100.0,
            WORKLOAD_INTERACTIVE
        ),
        -75
    );
    assert_eq!(
        fan_bias(
            60.0,
            60.0,
            10.0,
            10.0,
            0.0,
            5.0,
            0,
            100.0,
            WORKLOAD_INTERACTIVE
        ),
        0
    );
}

#[test]
fn a_single_warm_band_answers_its_own_bonus() {
    assert_eq!(
        fan_bias(68.0, 60.0, 10.0, 10.0, 0.0, 5.0, 0, 100.0, WORKLOAD_IDLE),
        60
    );
}
