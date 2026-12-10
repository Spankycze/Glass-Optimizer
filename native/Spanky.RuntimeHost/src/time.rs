use std::fmt;

use std::time::{Instant, SystemTime, UNIX_EPOCH};


use serde::{Deserialize, Deserializer, Serialize, Serializer};

use windows::Win32::System::Performance::{QueryPerformanceCounter, QueryPerformanceFrequency};


pub const TICKS_PER_SECOND: i64 = 10_000_000;

const TICKS_AT_UNIX_EPOCH: i64 = 621_355_968_000_000_000;

const TICKS_PER_DAY: i64 = 864_000_000_000;

const MAX_TICKS: i64 = 3_155_378_975_999_999_999;

#[derive(Clone, Copy, Debug, Eq, PartialEq, Ord, PartialOrd)]
pub struct DotNetDateTime(i64);

struct DateFields {
    year: i32,
    month: u32,
    day: u32,
}

#[derive(Clone, Copy)]
struct TimeFields {
    hour: u32,
    minute: u32,
    second: u32,
}

mod part1;
mod part2;

#[allow(unused_imports)]
pub use part2::{monotonic_now, parse_heartbeat, qpc_frequency, qpc_now};
#[cfg(test)]
mod tests;
