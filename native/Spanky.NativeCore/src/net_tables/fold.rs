//! The OrdinalIgnoreCase fold table, one module per script.
//!
//! `char.ToUpperInvariant` folds per UTF-16 code unit and its lowercase entries
//! sit in every script block, so each script keeps its own key-sorted table and
//! `FOLD` merges them back into the single key-sorted table the binary search
//! in `net_semantics` expects.

mod armenian;
mod cherokee;
mod coptic;
mod cyrillic;
mod georgian;
mod glagolitic;
mod greek;
mod latin;
mod symbols;

/// Number of per-script tables merged into [`FOLD`].
const PARTS: usize = 9;

/// Merges key-sorted tables into one. The checks are const-evaluated, so an
/// unsorted or overlapping script table fails the build instead of quietly
/// answering the binary search with the wrong entry.
const fn merge<const N: usize>(parts: [&[(u16, u16)]; PARTS]) -> [(u16, u16); N] {
    let mut merged = [(0u16, 0u16); N];
    let mut cursors = [0usize; PARTS];
    let mut slot = 0usize;
    while slot < N {
        let mut pick = PARTS;
        let mut index = 0usize;
        while index < PARTS {
            let cursor = cursors[index];
            if cursor < parts[index].len() {
                let candidate = parts[index][cursor];
                if pick == PARTS || candidate.0 < parts[pick][cursors[pick]].0 {
                    pick = index;
                }
            }
            index += 1;
        }
        if pick == PARTS {
            panic!("the script tables hold fewer entries than FOLD");
        }
        merged[slot] = parts[pick][cursors[pick]];
        cursors[pick] += 1;
        if slot > 0 && merged[slot].0 <= merged[slot - 1].0 {
            panic!("the script tables overlap or are unsorted");
        }
        slot += 1;
    }
    merged
}

pub(crate) static FOLD: [(u16, u16); 1189] = merge([
    &armenian::FOLD,
    &cherokee::FOLD,
    &coptic::FOLD,
    &cyrillic::FOLD,
    &georgian::FOLD,
    &glagolitic::FOLD,
    &greek::FOLD,
    &latin::FOLD,
    &symbols::FOLD,
]);
