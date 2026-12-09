// Generated from .NET char.ToUpperInvariant and char.IsLetterOrDigit.
// Exact per-code-unit parity tables for OrdinalIgnoreCase and letter/digit checks.

mod fold;
mod letter_digit;

pub(crate) use fold::*;
pub use letter_digit::*;

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_letter_digit_table_stays_ordered_for_the_search_it_feeds() {
        // Ascending, non-overlapping ranges, which is what the custom range
        // search in `net_semantics::is_letter_or_digit` relies on.
        assert!(LETTER_DIGIT.iter().all(|&(lo, hi)| lo <= hi));
        assert!(LETTER_DIGIT.windows(2).all(|pair| pair[0].1 < pair[1].0));
    }
}
