//! Journal status codes reported through `out_status` and as parse errors.

pub(super) const JOURNAL_OK: i32 = 0;
pub(super) const JOURNAL_ERR_OVERSIZED: i32 = 1;
pub(super) const JOURNAL_ERR_INVALID_UTF8: i32 = 2;
pub(super) const JOURNAL_ERR_INVALID_JSON: i32 = 3;
pub(super) const JOURNAL_ERR_INVALID_COUNT: i32 = 4;
pub(super) const JOURNAL_ERR_ENTRY_NOT_OBJECT: i32 = 5;
pub(super) const JOURNAL_ERR_DUPLICATE_OR_UNEXPECTED_FIELD: i32 = 6;
pub(super) const JOURNAL_ERR_MISSING_OR_INVALID_FIELD: i32 = 7;
pub(super) const JOURNAL_ERR_INCONSISTENT_MISSING_ORIGINAL: i32 = 8;
pub(super) const JOURNAL_ERR_UNSAFE_OR_DUPLICATE_ENDPOINT: i32 = 9;
