use std::io;

mod functions;
mod samples;
mod system;
mod trial;
mod tuner;

pub(crate) use tuner::AdaptivePowerEppTuner;

const REFERENCE_EPP: i32 = 20;
const CANDIDATE_EPP: i32 = 12;
const SAMPLES_PER_WINDOW: usize = 6;
const MAX_INVALID_SAMPLES: u8 = 10;
const MAX_REASON_TEXT: usize = 1024 * 1024;
const MAX_SNAPSHOT_BYTES: usize = 4 * 1024 * 1024;
const MAX_STORE_BYTES: u64 = 1024 * 1024;
const EVIDENCE_UNAVAILABLE: &str = "NativeCore performance evidence unavailable";
const ACCUMULATOR_UNAVAILABLE: &str = "NativeCore process accumulator unavailable";

fn utf16(value: &str) -> Vec<u16> {
    value.encode_utf16().collect()
}

fn text_length(value: &[u16]) -> i32 {
    i32::try_from(value.len()).unwrap_or(i32::MAX)
}

fn invalid_data(message: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, message)
}

#[cfg(test)]
mod tests;
