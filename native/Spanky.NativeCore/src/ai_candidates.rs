const MAX_NAME: usize = 32_768;
const MAX_TEXT: usize = 1_048_576;
const MAX_COMPONENTS: usize = 4096;
const MAX_PROCESSES: usize = 65_536;

mod accumulator;
mod cache;
mod foreground;
mod priority;
mod query;
mod text;

// The ABI layouts stay re-exported under this module's original paths.
#[allow(unused_imports)]
pub use accumulator::CandidateAccumulator;
#[allow(unused_imports)]
pub use cache::PageCacheEntry;
#[allow(unused_imports)]
pub use foreground::{
    ForegroundResponseProbeInput, ForegroundResponseSnapshot, ForegroundResponseWindow,
};
pub(crate) use text::ordinal_equal;

#[cfg(test)]
mod tests;
