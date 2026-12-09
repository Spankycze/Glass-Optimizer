//! The per-code-unit fold table, split by script so each block stays readable.
//!
//! Generated from .NET `char.ToUpperInvariant`. `fold_of` is the lookup
//! `net_semantics::fold_unit` uses once its ASCII fast path has not answered.

mod cherokee;
mod cyrillic;
mod georgian;
mod glagolitic;
mod greek;
mod latin;
mod symbols;

/// `char.ToUpperInvariant` for one unit, or `None` when the unit folds to
/// itself. A unit is looked up only in the script block its high byte names.
pub(crate) fn fold_of(unit: u16) -> Option<u16> {
    let table = table_for(unit >> 8)?;
    table
        .binary_search_by_key(&unit, |&(key, _)| key)
        .ok()
        .map(|index| table[index].1)
}

/// The script block a unit belongs to, selected by its high byte.
fn table_for(high: u16) -> Option<&'static [(u16, u16)]> {
    Some(match high {
        0x00..=0x02 | 0x1D | 0x1E | 0xA7 | 0xAB => latin::FOLD,
        0x03 | 0x1F => greek::FOLD,
        0x04 | 0x05 | 0x1C | 0xA6 => cyrillic::FOLD,
        0x10 | 0x2D => georgian::FOLD,
        0x2C => glagolitic::FOLD,
        0x21 | 0x24 | 0xFF => symbols::FOLD,
        0x13 => cherokee::FOLD,
        _ => return None,
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    fn blocks() -> [&'static [(u16, u16)]; 7] {
        [
            cherokee::FOLD,
            cyrillic::FOLD,
            georgian::FOLD,
            glagolitic::FOLD,
            greek::FOLD,
            latin::FOLD,
            symbols::FOLD,
        ]
    }

    #[test]
    fn every_block_is_ordered_and_reached_by_its_own_high_byte() {
        let mut keys = Vec::new();
        for block in blocks() {
            assert!(
                block.windows(2).all(|pair| pair[0].0 < pair[1].0),
                "blok není seřazený"
            );
            for &(key, value) in block {
                assert_eq!(fold_of(key), Some(value), "U+{key:04X}");
                keys.push(key);
            }
        }
        // The blocks partition the folded set: no unit is listed twice, and the
        // total is the size .NET's table had before the split.
        let listed = keys.len();
        keys.sort_unstable();
        keys.dedup();
        assert_eq!(keys.len(), listed, "unit je v tabulce dvakrát");
        assert_eq!(listed, 1189);
    }

    #[test]
    fn a_unit_no_block_lists_folds_to_itself() {
        let listed: std::collections::HashSet<u16> = blocks()
            .iter()
            .flat_map(|block| block.iter().map(|&(key, _)| key))
            .collect();
        for unit in 0u16..=0xFFFF {
            if listed.contains(&unit) {
                continue;
            }
            assert_eq!(fold_of(unit), None, "U+{unit:04X}");
        }
    }
}
