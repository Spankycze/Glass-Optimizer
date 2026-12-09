//! AI candidate admission, UI page-cache eviction and foreground-response FFI.
//!
//! Split along its seams: bounded text helpers, priority and trusted-path rules,
//! page-cache eviction, admission queries, the stateful accumulator and the
//! foreground response probe. Every export and its ABI stays unchanged.

mod accumulator;
mod cache;
mod foreground;
mod priority;
mod query;
mod text;

pub(crate) use text::ordinal_equal;

const MAX_NAME: usize = 32_768;
const MAX_TEXT: usize = 1_048_576;
const MAX_COMPONENTS: usize = 4096;
const MAX_PROCESSES: usize = 65_536;

#[cfg(test)]
mod tests;
