//! Journal size caps and result codes.

pub(super) const MAX_JOURNAL_BYTES: usize = 512 * 1024;
pub(super) const MAX_JOURNAL_ENTRIES: usize = 1024;
pub(super) const MAX_JSON_DEPTH: usize = 64;
pub(super) const MAX_PATH_UNITS: usize = 1024;

pub(super) const RENDER_PREFIX: &str =
    "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\MMDevices\\Audio\\Render\\";
pub(super) const CAPTURE_PREFIX: &str =
    "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\MMDevices\\Audio\\Capture\\";

pub(crate) const JOURNAL_OK: i32 = 0;
pub(crate) const JOURNAL_ERR_OVERSIZED: i32 = 1;
pub(crate) const JOURNAL_ERR_INVALID_UTF8: i32 = 2;
pub(crate) const JOURNAL_ERR_INVALID_JSON: i32 = 3;
pub(crate) const JOURNAL_ERR_INVALID_COUNT: i32 = 4;
pub(crate) const JOURNAL_ERR_ENTRY_NOT_OBJECT: i32 = 5;
pub(crate) const JOURNAL_ERR_DUPLICATE_OR_UNEXPECTED_FIELD: i32 = 6;
pub(crate) const JOURNAL_ERR_MISSING_OR_INVALID_FIELD: i32 = 7;
pub(crate) const JOURNAL_ERR_INCONSISTENT_MISSING_ORIGINAL: i32 = 8;
pub(crate) const JOURNAL_ERR_UNSAFE_OR_DUPLICATE_ENDPOINT: i32 = 9;
