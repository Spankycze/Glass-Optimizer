mod classify_tests;
mod compute_tests;
mod engine_tests;
mod overhead_tests;
mod quiet_tests;

const NOW: i64 = 1_000_000_000_000_000_000;

fn units(text: &str) -> Vec<u16> {
    let mut units: Vec<u16> = text.encode_utf16().collect();
    units.push(0);
    units
}
