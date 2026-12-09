use super::reducer::*;
use super::*;

fn units(text: &str) -> Vec<u16> {
    text.encode_utf16().collect()
}

#[test]
fn a_label_ranks_by_the_first_tier_it_matches() {
    assert_eq!(rank_by_needles(&units("Ambient"), BOARD_SENSOR_TIERS), 0);
    assert_eq!(rank_by_needles(&units("Chipset"), BOARD_SENSOR_TIERS), 1);
    assert_eq!(rank_by_needles(&units("Unknown"), BOARD_SENSOR_TIERS), 2);
}

#[test]
fn a_cpu_temperature_priority_falls_back_to_the_hardware_label() {
    assert_eq!(cpu_temperature_priority(&units("cpu"), &units("Tdie")), 0);
    assert_eq!(
        cpu_temperature_priority(&units("cpu"), &units("Core #1")),
        1
    );
    assert_eq!(
        cpu_temperature_priority(&units("Ryzen"), &units("Sensor 3")),
        2
    );
    assert_eq!(
        cpu_temperature_priority(&units("Board"), &units("Sensor 3")),
        3
    );
}

#[test]
fn a_candidate_outranks_when_it_ranks_better_or_wins_the_tie_break() {
    let reading =
        Reading::new(&units("cpu"), &units("Tdie"), 60.0).unwrap_or_else(|| unreachable!());
    let current = Some((&reading, 3));
    assert!(outranks(2, 50.0, current, TEMPERATURE_TIE_BREAK_RANK));
    assert!(!outranks(3, 50.0, current, TEMPERATURE_TIE_BREAK_RANK));
    assert!(outranks(3, 61.0, current, TEMPERATURE_TIE_BREAK_RANK));
    assert!(!outranks(3, 61.0, current, TIE_BREAK_NONE));
    assert!(outranks(9, 0.0, None, TIE_BREAK_NONE));
}

#[test]
fn a_strict_unflagged_temperature_and_an_out_of_range_one_are_not_kept() {
    let mut reducer = CpuTelemetryReducer::new();
    reducer.add(
        &units("cpu"),
        &units("Tdie"),
        KIND_TEMPERATURE,
        60.0,
        FLAG_STRICT,
    );
    assert!(reducer.temp.is_none());
    reducer.add(
        &units("cpu"),
        &units("Tdie"),
        KIND_TEMPERATURE,
        60.0,
        FLAG_STRICT | FLAG_CPU,
    );
    assert_eq!(reducer.temp_rank, 0);
    reducer.add(
        &units("cpu"),
        &units("Tdie"),
        KIND_TEMPERATURE,
        200.0,
        FLAG_CPU,
    );
    assert_eq!(
        reducer.temp.as_ref().map(|reading| reading.value),
        Some(60.0)
    );
    reducer.add(
        &units("cpu"),
        &units("Tdie"),
        KIND_TEMPERATURE,
        4.0,
        FLAG_CPU,
    );
    assert_eq!(
        reducer.temp.as_ref().map(|reading| reading.value),
        Some(60.0)
    );
}

#[test]
fn a_better_temperature_rank_replaces_and_an_equal_last_rank_keeps_the_larger_value() {
    let mut reducer = CpuTelemetryReducer::new();
    reducer.add(
        &units("board"),
        &units("Unknown 1"),
        KIND_TEMPERATURE,
        50.0,
        FLAG_CPU,
    );
    assert_eq!(reducer.temp_rank, 3);
    reducer.add(
        &units("cpu"),
        &units("Tdie"),
        KIND_TEMPERATURE,
        40.0,
        FLAG_CPU,
    );
    assert_eq!(reducer.temp_rank, 0);

    let mut reducer = CpuTelemetryReducer::new();
    reducer.add(
        &units("x"),
        &units("Unknown 1"),
        KIND_TEMPERATURE,
        50.0,
        FLAG_CPU,
    );
    reducer.add(
        &units("x"),
        &units("Unknown 2"),
        KIND_TEMPERATURE,
        55.0,
        FLAG_CPU,
    );
    assert_eq!(
        reducer.temp.as_ref().map(|reading| reading.value),
        Some(55.0)
    );
    reducer.add(
        &units("x"),
        &units("Unknown 3"),
        KIND_TEMPERATURE,
        45.0,
        FLAG_CPU,
    );
    assert_eq!(
        reducer.temp.as_ref().map(|reading| reading.value),
        Some(55.0)
    );
}

#[test]
fn only_a_board_tier_sensor_is_kept_within_the_board_range() {
    let mut reducer = CpuTelemetryReducer::new();
    reducer.add(
        &units("x"),
        &units("Bogus"),
        KIND_TEMPERATURE,
        40.0,
        FLAG_BOARD,
    );
    assert!(reducer.board.is_none());
    reducer.add(
        &units("x"),
        &units("Chipset"),
        KIND_TEMPERATURE,
        40.0,
        FLAG_BOARD,
    );
    assert_eq!(reducer.board_rank, 1);
    reducer.add(
        &units("x"),
        &units("System"),
        KIND_TEMPERATURE,
        40.0,
        FLAG_BOARD,
    );
    assert_eq!(reducer.board_rank, 0);
    reducer.add(
        &units("x"),
        &units("System"),
        KIND_TEMPERATURE,
        130.0,
        FLAG_BOARD,
    );
    assert_eq!(
        reducer.board.as_ref().map(|reading| reading.value),
        Some(40.0)
    );
}

#[test]
fn a_load_outside_the_range_is_ignored_and_a_better_rank_wins() {
    let mut reducer = CpuTelemetryReducer::new();
    reducer.add(&units("cpu"), &units("Sensor 5"), KIND_LOAD, 120.0, 0);
    assert!(reducer.load.is_none());
    assert_eq!(
        reducer.first_raw_load_hardware.as_deref(),
        Some(&units("cpu")[..])
    );
    reducer.add(&units("cpu"), &units("Sensor 5"), KIND_LOAD, 20.0, 0);
    assert_eq!(reducer.load_rank, 2);
    reducer.add(&units("cpu"), &units("CPU Total"), KIND_LOAD, 10.0, 0);
    assert_eq!(reducer.load_rank, 0);
    reducer.add(&units("cpu"), &units("CPU Total"), KIND_LOAD, 30.0, 0);
    assert_eq!(
        reducer.load.as_ref().map(|reading| reading.value),
        Some(10.0)
    );
}

#[test]
fn a_gpu_flagged_load_is_not_kept_but_still_records_its_hardware() {
    let mut reducer = CpuTelemetryReducer::new();
    assert!(reducer.add(
        &units("gpu"),
        &units("CPU Total"),
        KIND_LOAD,
        30.0,
        FLAG_GPU
    ));
    assert!(reducer.load.is_none());
    assert_eq!(
        reducer.first_raw_load_hardware.as_deref(),
        Some(&units("gpu")[..])
    );
}

#[test]
fn clocks_accumulate_only_from_cpu_sensors_inside_the_range() {
    let mut reducer = CpuTelemetryReducer::new();
    reducer.add(&units("cpu"), &units("Core #1"), KIND_CLOCK, 4000.0, 0);
    reducer.add(&units("cpu"), &units("Core #2"), KIND_CLOCK, 3800.0, 0);
    reducer.add(&units("cpu"), &units("Bus"), KIND_CLOCK, 100.0, 0);
    reducer.add(&units("cpu"), &units("Bus"), KIND_CLOCK, 5000.0, 0);
    assert_eq!(reducer.clock_count, 2);
    assert_eq!(reducer.clock_sum, 7800.0);
    assert_eq!(
        reducer.first_raw_clock_hardware.as_deref(),
        Some(&units("cpu")[..])
    );
}

#[test]
fn power_prefers_the_package_and_breaks_ties_by_the_larger_value() {
    let mut reducer = CpuTelemetryReducer::new();
    reducer.add(&units("cpu"), &units("Other"), KIND_POWER, 50.0, 0);
    assert_eq!(reducer.power_rank, 2);
    reducer.add(&units("cpu"), &units("Other"), KIND_POWER, 40.0, 0);
    assert_eq!(
        reducer.power.as_ref().map(|reading| reading.value),
        Some(50.0)
    );
    reducer.add(&units("cpu"), &units("Package"), KIND_POWER, 70.0, 0);
    assert_eq!(reducer.power_rank, 0);
    reducer.add(&units("cpu"), &units("PPT"), KIND_POWER, 90.0, 0);
    assert_eq!(reducer.power_rank, 0);
    reducer.add(&units("cpu"), &units("Other"), KIND_POWER, 2000.0, 0);
    assert_eq!(
        reducer.power.as_ref().map(|reading| reading.value),
        Some(70.0)
    );
}
