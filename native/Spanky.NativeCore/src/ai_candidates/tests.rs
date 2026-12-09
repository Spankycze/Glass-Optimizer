use super::cache::*;
use super::foreground::*;

mod accumulator_tests;
mod cache_tests;
mod foreground_tests;
mod priority_tests;
mod query_tests;
mod text_tests;

fn units(text: &str) -> Vec<u16> {
    text.encode_utf16().collect()
}

#[test]
fn the_published_struct_sizes_stay_pinned() {
    // The managed side mirrors these layouts field by field.
    assert_eq!(std::mem::size_of::<PageCacheEntry>(), 24);
    assert_eq!(std::mem::size_of::<ForegroundResponseProbeInput>(), 32);
    assert_eq!(std::mem::size_of::<ForegroundResponseSnapshot>(), 32);
    assert_eq!(std::mem::size_of::<ForegroundResponseWindow>(), 48);
}
