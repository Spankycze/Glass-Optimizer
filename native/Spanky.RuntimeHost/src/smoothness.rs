use std::io;
use std::path::PathBuf;
use std::sync::Arc;

use serde::{Deserialize, Serialize};

use crate::atomic_file::write_text_atomic;
use crate::native::NativeCore;
use crate::paths::program_data_root;
use crate::time::{DotNetDateTime, TICKS_PER_SECOND};

const SAMPLE_INTERVAL_TICKS: i64 = 30 * TICKS_PER_SECOND;
const RELAXED_SAMPLE_INTERVAL_TICKS: i64 = 45 * TICKS_PER_SECOND;
const RECOVERY_COOLDOWN_TICKS: i64 = 120 * TICKS_PER_SECOND;
const PERSIST_INTERVAL_TICKS: i64 = 90 * TICKS_PER_SECOND;
const CURRENT_MAX_AGE_TICKS: i64 = 120 * TICKS_PER_SECOND;
const QUIET_SAMPLES_REQUIRED: i32 = 3;
const MAX_SUSTAINED_SAMPLES: i32 = 3;
const LOGICAL_PROCESSOR_BUFFER_BYTES: usize = 64;
const KIND_UTC: u8 = 1;

mod exports;
mod health;
mod policy;
mod readers;
mod sample;
mod service;

pub use health::AiSystemSmoothnessHealth;
pub use service::AiSystemSmoothnessGuardService;

#[cfg(test)]
use policy::adaptive_sample_interval_ticks;

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn adaptive_sample_interval_relaxes_during_game_and_quiet_normal() {
        assert_eq!(
            adaptive_sample_interval_ticks(true, "Gaming", 0, 55.0, false),
            RELAXED_SAMPLE_INTERVAL_TICKS
        );
        assert_eq!(
            adaptive_sample_interval_ticks(false, "Normal", QUIET_SAMPLES_REQUIRED, 8.0, false),
            RELAXED_SAMPLE_INTERVAL_TICKS
        );
        assert_eq!(
            adaptive_sample_interval_ticks(false, "Normal", QUIET_SAMPLES_REQUIRED, 25.0, false),
            SAMPLE_INTERVAL_TICKS
        );
        assert_eq!(
            adaptive_sample_interval_ticks(false, "Normal", 1, 5.0, false),
            SAMPLE_INTERVAL_TICKS
        );
        assert_eq!(
            adaptive_sample_interval_ticks(false, "Normal", QUIET_SAMPLES_REQUIRED, 5.0, true),
            SAMPLE_INTERVAL_TICKS
        );
    }
}
