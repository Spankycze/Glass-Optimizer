//! Conservative known-executable game recognition, owned by NativeCore.
//!
//! The table only feeds the `gameActive` workload signal. It deliberately has
//! no effect on process priority or on CPU read suppression.

use crate::net_semantics::{fold_unit, units_are_blank};

const MAX_NAME: usize = 32_768;

const KNOWN_GAME_NAMES: &[&str] = &[
    "DiabloImmortal",
    "Diablo Immortal",
    "Diablo IV",
    "DiabloIV",
    "cs2",
    "dota2",
    "VALORANT-Win64-Shipping",
    "FortniteClient-Win64-Shipping",
    "r5apex",
    "Overwatch",
    "destiny2",
    "GTA5",
    "GTA5_Enhanced",
    "RDR2",
    "Cyberpunk2077",
    "eldenring",
    "RocketLeague",
    "RainbowSix",
    "RainbowSix_Vulkan",
    "League of Legends",
    "Minecraft.Windows",
    "RobloxPlayerBeta",
    "Warframe.x64",
    "HogwartsLegacy",
    "starfield",
    "bg3",
    "bf2042",
    "cod",
    "BlackOps6",
    "Wow",
    "WowClassic",
    "PathOfExile",
    "PathOfExile_x64",
    "TheFinals",
    "Helldivers2",
    "MonsterHunterWorld",
];

fn ascii_ordinal_unit(unit: u16) -> Option<u8> {
    if matches!(unit, 0x0131 | 0x017f) {
        return None;
    }
    let folded = fold_unit(unit);
    (folded <= 127).then_some(folded as u8)
}

fn ascii_ordinal_eq(left: &[u16], right: &[u8]) -> bool {
    left.len() == right.len()
        && left
            .iter()
            .copied()
            .zip(right.iter().copied())
            .all(|(unit, expected)| {
                ascii_ordinal_unit(unit)
                    .is_some_and(|actual| actual.eq_ignore_ascii_case(&expected))
            })
}

/// Process names only, never paths or command lines, with an optional
/// case-insensitive `.exe` suffix.
pub(crate) fn known_game_units(name: &[u16]) -> bool {
    if units_are_blank(name) {
        return false;
    }
    let suffix = b".exe";
    let name = if name.len() >= suffix.len()
        && ascii_ordinal_eq(&name[name.len() - suffix.len()..], suffix)
    {
        &name[..name.len() - suffix.len()]
    } else {
        name
    };
    if name.is_empty() || name.iter().any(|&u| matches!(u, 0x5c | 0x2f | 0x3a | 0x22)) {
        return false;
    }
    KNOWN_GAME_NAMES
        .iter()
        .any(|expected| ascii_ordinal_eq(name, expected.as_bytes()))
}

#[no_mangle]
pub extern "C" fn spanky_ai_known_game(name: *const u16, length: u32) -> i32 {
    if length == 0 {
        return i32::from(known_game_units(&[]));
    }
    if length as usize > MAX_NAME || name.is_null() || !name.is_aligned() {
        return -1;
    }
    let name = unsafe { std::slice::from_raw_parts(name, length as usize) };
    i32::from(known_game_units(name))
}
