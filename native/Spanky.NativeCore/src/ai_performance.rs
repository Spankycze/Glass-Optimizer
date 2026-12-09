const MAX_SAMPLES: usize = 4096;
const TICKS_PER_SECOND: i64 = 10_000_000;
const MAX_DATETIME_TICKS: i64 = 3_155_378_975_999_999_999;
const CPU_COMPARISON_WINDOW_TICKS: i64 = 60 * TICKS_PER_SECOND;
const TELEMETRY_FRESH_TICKS: i64 = 30 * TICKS_PER_SECOND;

mod compare;
mod epp;
mod epp_evidence;
mod samples;
mod sampling;
mod statistics;

#[cfg(test)]
mod tests;
