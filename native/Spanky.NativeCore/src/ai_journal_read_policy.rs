//! Pure read-policy, strict BOM/Unicode decoding, and safe-preset exclusion
//! rules for `AiJournalSnapshotReadPolicy.cs` and `SafePresetProfileService.cs`
//! (Wave 12, ABI 0x000D9000).
//!
//! Kept strictly disjoint from `ai_journal.rs`.

use std::cmp::Ordering;
use std::collections::HashSet;
use std::panic::catch_unwind;

use crate::net_semantics::is_cs_whitespace;

const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;
const REJECTED_CACHE_TTL_TICKS: i64 = 150_000_000; // 15 seconds
const MAX_JOURNAL_FILE_BYTES: usize = 16 * 1024 * 1024;
const MAX_EXCLUSIONS_BYTES: usize = 1_048_576;
const MAX_TWEAK_ID_BYTES: usize = 4_096;

pub(crate) const JOURNAL_DECODE_OK: i32 = 0;
pub(crate) const JOURNAL_DECODE_BUFFER_TOO_SMALL: i32 = 1;
pub(crate) const JOURNAL_DECODE_MALFORMED_UNICODE: i32 = 2;

pub(crate) const PRESET_VALIDATE_OK: i32 = 0;
pub(crate) const PRESET_VALIDATE_INVALID_EXCLUSION: i32 = 1;

pub(crate) const PRESET_NORMALIZE_OK: i32 = 0;
pub(crate) const PRESET_NORMALIZE_BUFFER_TOO_SMALL: i32 = 1;

mod encoding;
mod journal;
mod ordinal;
mod preset;

#[allow(unused_imports)]
pub use journal::{spanky_ai_journal_can_reuse_rejected, spanky_ai_journal_decode_strict_utf8};
#[allow(unused_imports)]
pub use preset::{
    spanky_safe_preset_allows_utf8, spanky_safe_preset_normalize_exclusions_utf8,
    spanky_safe_preset_validate_exclusions_utf8,
};

#[cfg(test)]
mod tests;
