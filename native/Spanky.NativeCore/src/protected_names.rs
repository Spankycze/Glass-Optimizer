//! The three name tables that stand in front of a delete, answered by the core.
//!
//! Each table is the whole decision of its rule and each rule guards removal:
//! the protected cache directory names are what the temporary sweep may never
//! touch, the retired component names are what a build has taken away so the
//! catalog must stop offering them, and the two legacy root names are the only
//! directories the startup cleanup is allowed to treat as its own - that one
//! runs without anybody asking. A table read wrongly in the permissive
//! direction deletes user data, so it is the boundary the port law allows:
//! the answer has to be fail-closed, not faster.
//!
//! All three rules compare one name with `StringComparison.OrdinalIgnoreCase`,
//! and all of their entries are pure ASCII. Above U+007F the two engines do not
//! share a case model: `crate::upgrade_table::fold_unit` folds a single unit
//! through `char::to_uppercase`, so it reads a long s as an `S` and a dotless i
//! as an `I`, while the managed comparison maps each unit through the invariant
//! case table and answers false for both. Rather than reproduce a table this
//! module does not need, it declines every name holding a unit at or above
//! U+007F and leaves it to the managed rule.
//!
//! Declining cannot withhold a match, and that is the property the probe
//! measures instead of assuming: a name can only equal one of these entries if
//! every one of its units folds to the ASCII unit in the same position, and a
//! sweep of all sixty-three thousand non-ASCII BMP units against every distinct
//! ASCII unit the three tables actually use finds no such fold. The gate
//! therefore only ever refuses names the managed rule refuses too.
//!
//! What stays managed is deliberately not a compromise: the name the first rule
//! asks about is `Path.GetFileName(Path.TrimEndingDirectorySeparator(path))`,
//! which is path grammar rather than this table, the `build >= 26100` gate of
//! the second rule is a version comparison the caller already makes, and the
//! third rule still inspects the directory itself - reparse point and emptiness
//! are what make a recognised name safe to remove, and no text answer replaces
//! looking at it.

use crate::tool_output::{all_ascii, equals_ignore_case};

/// `SafeTempCleanupService.IsProtectedCacheDirectoryName`: cached shader
/// bytecode, driver caches and browser GPU stores, by exact directory name.
const PROTECTED_CACHE_NAMES: [&str; 9] = [
    "ShaderCache",
    "GPUCache",
    "D3DSCache",
    "DXCache",
    "GLCache",
    "NV_Cache",
    "DawnCache",
    "GrShaderCache",
    "Code Cache",
];

/// `WindowsComponentCatalogPolicy.IsRetired`: components the 26100 build
/// removed. The build gate itself stays with the caller.
const RETIRED_COMPONENTS: [&str; 5] = [
    "AJRouter",
    "SharedRealitySvc",
    "spectrum",
    "perceptionsimulation",
    "MixedRealityOpenXRSvc",
];

/// `DataRootCleanupService.IsRecognizedLegacyRoot`: the only two names the
/// startup cleanup may read as its own old data root.
const LEGACY_ROOT_NAMES: [&str; 2] = ["SpankyhoOptimizerLegacy", "SpankyhoOptimizerOld"];

/// `IsProtectedCacheDirectoryName` for the name the caller already extracted.
pub fn cache_directory_is_protected(units: &[u16]) -> Option<bool> {
    is_member(units, &PROTECTED_CACHE_NAMES)
}

/// The name half of `IsRetired`, which is what the rule asks of a text it holds.
pub fn retired_component_matches(units: &[u16]) -> Option<bool> {
    is_member(units, &RETIRED_COMPONENTS)
}

/// The name test of `IsRecognizedLegacyRoot`, before the directory is inspected.
pub fn legacy_root_name_is_recognized(units: &[u16]) -> Option<bool> {
    is_member(units, &LEGACY_ROOT_NAMES)
}

/// Membership in an ignore-case table, ASCII branch only. An empty name is a
/// verdict of `false`: none of these tables holds an empty entry, so unlike the
/// bounds of davka 101 no managed prelude is vacuously different here.
fn is_member(units: &[u16], table: &[&str]) -> Option<bool> {
    if !all_ascii(units) {
        return None;
    }
    Some(table.iter().any(|name| equals_ignore_case(units, name)))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn ask(units: &[u16], table: &[&str]) -> Option<bool> {
        is_member(units, table)
    }

    fn units(text: &str) -> Vec<u16> {
        text.encode_utf16().collect()
    }

    #[test]
    fn every_entry_is_pure_ascii_so_the_gate_cannot_hide_a_match() {
        // The decline above U+007F only costs nothing while the needles are
        // ASCII; a non-ASCII entry added later would be answered by the managed
        // rule alone and this module would quietly stop covering it.
        let tables: [&[&str]; 3] = [
            &PROTECTED_CACHE_NAMES,
            &RETIRED_COMPONENTS,
            &LEGACY_ROOT_NAMES,
        ];
        for table in tables {
            for name in table {
                assert!(
                    name.chars().all(|c| (c as u32) < 0x0080),
                    "{name} is not ASCII"
                );
            }
        }
    }

    #[test]
    fn a_table_entry_is_a_member_whichever_way_it_is_spelled() {
        for name in PROTECTED_CACHE_NAMES {
            assert_eq!(cache_directory_is_protected(&units(name)), Some(true));
            assert_eq!(
                cache_directory_is_protected(&units(&name.to_uppercase())),
                Some(true),
                "lost {} upper",
                name.to_uppercase()
            );
            assert_eq!(
                cache_directory_is_protected(&units(&name.to_lowercase())),
                Some(true),
                "lost {} lower",
                name.to_lowercase()
            );
        }
        for name in RETIRED_COMPONENTS {
            assert_eq!(retired_component_matches(&units(name)), Some(true));
            assert_eq!(
                retired_component_matches(&units(&name.to_uppercase())),
                Some(true)
            );
        }
        for name in LEGACY_ROOT_NAMES {
            assert_eq!(legacy_root_name_is_recognized(&units(name)), Some(true));
            assert_eq!(
                legacy_root_name_is_recognized(&units(&name.to_lowercase())),
                Some(true)
            );
        }
    }

    #[test]
    fn a_name_that_is_not_the_entry_is_not_a_member() {
        // Deliberately narrow: these are the near-misses the managed rule also
        // rejects, and a broadly matching table would delete the caches.
        for name in [
            "",
            "Cache",
            "shader",
            "ShaderCache ",
            " ShaderCache",
            "Shader.Caches",
            "Code  Cache",
            "Code_Cache",
            "CodeCache",
            "GPUCache2",
            "D3DS_cache",
        ] {
            assert_eq!(
                cache_directory_is_protected(&units(name)),
                Some(false),
                "protected {name:?}"
            );
        }
        for name in [
            "",
            "AJRouter2",
            "AJ Router",
            "Spectrum+",
            "mixedrealityopenxr",
            "svc",
        ] {
            assert_eq!(
                retired_component_matches(&units(name)),
                Some(false),
                "retired {name:?}"
            );
        }
        for name in [
            "",
            "SpankyhoOptimizer",
            "SpankyhoOptimizerLegacy2",
            "SpankyhoOptimizerOlder",
            "Old",
        ] {
            assert_eq!(
                legacy_root_name_is_recognized(&units(name)),
                Some(false),
                "legacy {name:?}"
            );
        }
    }

    #[test]
    fn a_table_is_not_shared_between_the_rules() {
        // Each caller asks its own table, so an entry of one must not answer
        // for another - "spectrum" is retired but not protected, "GPUCache" is
        // protected but registered, and neither is a legacy root name.
        assert_eq!(
            cache_directory_is_protected(&units("spectrum")),
            Some(false)
        );
        assert_eq!(retired_component_matches(&units("GPUCache")), Some(false));
        assert_eq!(
            legacy_root_name_is_recognized(&units("ShaderCache")),
            Some(false)
        );
        assert_eq!(
            cache_directory_is_protected(&units("SpankyhoOptimizerOld")),
            Some(false)
        );
    }

    #[test]
    fn a_name_outside_ascii_is_no_verdict() {
        // The managed comparison answers false for all four of these; the
        // single-unit fold of this module would have answered true for the
        // first two, so the gate is what keeps the verdict honest.
        assert_eq!(
            ask(&units("\u{17F}haderCache"), &PROTECTED_CACHE_NAMES),
            None
        );
        assert_eq!(
            ask(&units("Code \u{17F}ache"), &PROTECTED_CACHE_NAMES),
            None
        );
        assert_eq!(
            ask(&units("percept\u{131}onsimulation"), &RETIRED_COMPONENTS),
            None
        );
        assert_eq!(
            ask(
                &units("SpankyhoOptimize\u{1D42B}Legacy"),
                &LEGACY_ROOT_NAMES
            ),
            None
        );
        // An accented letter that matches nothing either way is still declined:
        // the rule owns its non-ASCII branch, however it answers.
        assert_eq!(ask(&units("\u{160}"), &PROTECTED_CACHE_NAMES), None);
        assert_eq!(ask(&units("spectrum-\u{11B}"), &RETIRED_COMPONENTS), None);
    }

    #[test]
    fn the_ascii_branch_is_arithmetic_not_a_looked_up_fold() {
        // Below U+0080 the only case-bearing units are the lowercase letters,
        // which is why the answer above is exact for every name the gate lets
        // through - including the space and the underscore, which have no case
        // in either engine.
        assert_eq!(
            cache_directory_is_protected(&units("code cache")),
            Some(true)
        );
        assert_eq!(cache_directory_is_protected(&units("nv_cache")), Some(true));
        assert_eq!(cache_directory_is_protected(&units("NV_CACE")), Some(false));
        assert_eq!(retired_component_matches(&units("AJROUTER")), Some(true));
    }
}
