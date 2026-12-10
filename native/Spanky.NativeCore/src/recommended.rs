//! Recommended policy only: no OS probes, mutations, strings or owned allocations.
//! UTF-16 lengths are code units (including NUL/unpaired surrogates); -1 is null.

use crate::ai_candidates::ordinal_equal;

use crate::net_semantics::is_cs_whitespace;


#[repr(C)]
pub struct RecommendedText {
    value: *const u16,
    length: i32,
}

// Managed RustNativeCore.RecommendedText mirrors this layout field by field.
const _: () = assert!(std::mem::size_of::<RecommendedText>() == 16);

#[repr(C)]
pub struct RecommendedInput {
    windows_build: i32,
    keep_features: u32,
    loaded: u8,
    supported: u8,
    tested: u8,
    recommended: u8,
    advanced: u8,
    excluded: u8,
    has_gpu: u8,
    has_network: u8,
    has_storage: u8,
    is_laptop: u8,
    has_printer: u8,
    has_bluetooth: u8,
    has_camera: u8,
    has_touch: u8,
}

// Managed RustNativeCore.RecommendedInput mirrors this layout field by field.
const _: () = assert!(std::mem::size_of::<RecommendedInput>() == 24);

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct RecommendedDecision {
    reason: u32,
    tier: u32,
    eligible: u32,
}

const _: [(); 24] = [(); std::mem::size_of::<RecommendedInput>()];

const _: [(); 12] = [(); std::mem::size_of::<RecommendedDecision>()];

// Stable reason/tier codes shared with RustNativeCore.Recommended.cs.
const NOT_LOADED: u32 = 1;

const UNSUPPORTED: u32 = 2;

const MANUAL: u32 = 3;

const EXCLUDED: u32 = 4;

const NO_GPU: u32 = 5;

const HAGS_BUILD: u32 = 6;

const NO_STORAGE: u32 = 7;

const NO_NETWORK: u32 = 8;

const LAPTOP_POWER: u32 = 9;

const DETECTED_PRINTER: u32 = 10;

const DETECTED_BLUETOOTH: u32 = 11;

const DETECTED_CAMERA: u32 = 12;

const DETECTED_TOUCH: u32 = 13;

const DETECTED_BATTERY: u32 = 14;

const LAPTOP_HEAT: u32 = 15;

const BLUETOOTH_PRESENT: u32 = 16;

const MEMORY_COMPRESSION: u32 = 17;

const HAGS: u32 = 18;

const TRIM: u32 = 19;

const NETWORK: u32 = 20;

const GENERAL_LAPTOP: u32 = 21;

const GENERAL: u32 = 22;

const VERSION_MESSAGE: u32 = 23;

const USED_FEATURE: u32 = 100; // + rule index, in the original order.
const BLOCKED_TIER: u32 = 1;

const MANUAL_TIER: u32 = 2;

const CUSTOM_TIER: u32 = 3;

const PROTECTED_TIER: u32 = 4;

const AUTO_PROTECTED_TIER: u32 = 5;

const SAFE_TIER: u32 = 6;

const REVALIDATE_TIER: u32 = 7;

const fn wide<const N: usize>(ascii: &[u8; N]) -> [u16; N] {
    let mut result = [0; N];
    let mut index = 0;
    while index < N {
        result[index] = ascii[index] as u16;
        index += 1;
    }
    result
}

type FeatureRule = (&'static [u16], &'static [&'static [u16]]);

const PRINTER: &[&[u16]] = &[&wide(b"spooler"), &wide(b"print")];

const BLUETOOTH: &[&[u16]] = &[&wide(b"bth"), &wide(b"bluetooth"), &wide(b"rfcomm")];

const USED_RULES: &[FeatureRule] = &[
    (&wide(b"printer"), PRINTER),
    (&wide(b"bluetooth"), BLUETOOTH),
    (&wide(b"xbox"), &[&wide(b"xbox"), &wide(b"xbl")]),
    (&wide(b"bio"), &[&wide(b"bio"), &wide(b"wbio")]),
    (&wide(b"phone"), &[&wide(b"phone")]),
    (
        &wide(b"camera"),
        &[&wide(b"camera"), &wide(b"frame"), &wide(b"stisvc")],
    ),
    (
        &wide(b"rdp"),
        &[&wide(b"rdp"), &wide(b"termservice"), &wide(b"umrdp")],
    ),
    (
        &wide(b"vpn"),
        &[&wide(b"ras"), &wide(b"vpn"), &wide(b"wan")],
    ),
    (&wide(b"touch"), &[&wide(b"tablet"), &wide(b"touch")]),
    (
        &wide(b"updates"),
        &[&wide(b"update"), &wide(b"wuauserv"), &wide(b"bits")],
    ),
    (
        &wide(b"store"),
        &[&wide(b"store"), &wide(b"appx"), &wide(b"clipsvc")],
    ),
    (
        &wide(b"notifications"),
        &[&wide(b"wpn"), &wide(b"notification")],
    ),
    (
        &wide(b"hyperv"),
        &[
            &wide(b"hyperv"),
            &wide(b"hypervisor"),
            &wide(b"vmp"),
            &wide(b"whp"),
            &wide(b"vbs"),
            &wide(b"hvci"),
        ],
    ),
];

const CAMERA: &[&[u16]] = &[
    &wide(b"camera"),
    &wide(b"frame"),
    &wide(b"stisvc"),
    &wide(b"scanner"),
];

const TOUCH: &[&[u16]] = &[
    &wide(b"tablet"),
    &wide(b"touch"),
    &wide(b"pen"),
    &wide(b"hid"),
];

const BATTERY: &[&[u16]] = &[&wide(b"battery"), &wide(b"power"), &wide(b"sensor")];

type Row = (bool, u32, u32);

type Presence = fn(&RecommendedInput) -> u8;

type Evidence = (Presence, &'static [&'static [u16]], u32);

struct Facts {
    hags: bool,
    trim: bool,
    network: bool,
}

const LAPTOP_POWER_IDS: [&[u16]; 3] = [
    &wide(b"sys.powerthrottle"),
    &wide(b"sys.hibernation"),
    &wide(b"sys.faststartup"),
];

const EVIDENCE_RULES: [Evidence; 5] = [
    (|input| input.has_printer, PRINTER, DETECTED_PRINTER),
    (|input| input.has_bluetooth, BLUETOOTH, DETECTED_BLUETOOTH),
    (|input| input.has_camera, CAMERA, DETECTED_CAMERA),
    (|input| input.has_touch, TOUCH, DETECTED_TOUCH),
    (|input| input.is_laptop, BATTERY, DETECTED_BATTERY),
];

#[cfg(test)]
mod tests;

mod part1;
mod part2;

#[allow(unused_imports)]
pub use part1::{spanky_recommended_profile};
#[allow(unused_imports)]
pub use part2::{spanky_recommended_evaluate};
