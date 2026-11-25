//! Conservative known-executable game recognition, owned by NativeCore.
//!
//! The table only feeds the `gameActive` workload signal. It deliberately has
//! no effect on process priority or on CPU read suppression.

use crate::ai_candidates::ordinal_equal;
use crate::net_semantics::is_cs_whitespace;
use std::sync::LazyLock;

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

fn units(value: &str) -> Vec<u16> {
    value.encode_utf16().collect()
}

static KNOWN_GAME_UNITS: LazyLock<Vec<Vec<u16>>> =
    LazyLock::new(|| KNOWN_GAME_NAMES.iter().map(|name| units(name)).collect());
static EXECUTABLE_SUFFIX: LazyLock<Vec<u16>> = LazyLock::new(|| units(".exe"));

fn is_blank(name: &[u16]) -> bool {
    name.is_empty()
        || name
            .iter()
            .all(|&unit| char::from_u32(unit as u32).is_some_and(is_cs_whitespace))
}

/// Process names only, never paths or command lines, with an optional
/// case-insensitive `.exe` suffix.
pub(crate) fn known_game_units(name: &[u16]) -> bool {
    if is_blank(name) {
        return false;
    }
    let suffix = EXECUTABLE_SUFFIX.len();
    let name = if name.len() >= suffix
        && ordinal_equal(&name[name.len() - suffix..], EXECUTABLE_SUFFIX.as_slice())
    {
        &name[..name.len() - suffix]
    } else {
        name
    };
    if name.is_empty() || name.iter().any(|&u| matches!(u, 0x5c | 0x2f | 0x3a | 0x22)) {
        return false;
    }
    KNOWN_GAME_UNITS
        .iter()
        .any(|expected| ordinal_equal(name, expected))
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
