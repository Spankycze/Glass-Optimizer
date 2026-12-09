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

unsafe fn text<'a>(value: *const u16, length: i32) -> Option<&'a [u16]> {
    if length == 0 {
        return Some(&[]);
    }
    if length < 0
        || value.is_null()
        || !value.is_aligned()
        || length as usize > isize::MAX as usize / std::mem::size_of::<u16>()
    {
        return None;
    }
    Some(std::slice::from_raw_parts(value, length as usize))
}

fn contains(value: &[u16], needle: &[u16], ignore_case: bool) -> bool {
    needle.is_empty()
        || value.windows(needle.len()).any(|part| {
            if ignore_case {
                ordinal_equal(part, needle)
            } else {
                part == needle
            }
        })
}

// An entry of length -1 or blank text is unknown, so the mask stays unpublished.
unsafe fn profile_mask(entries: *const RecommendedText, count: i32) -> Result<u32, i32> {
    if count < 0 || count as usize > isize::MAX as usize / std::mem::size_of::<RecommendedText>() {
        return Err(-1);
    }
    if entries.is_null() || !entries.is_aligned() {
        return Err(-1);
    }
    let mut mask = 0;
    for entry in std::slice::from_raw_parts(entries, count as usize) {
        mask |= entry_mask(entry)?;
    }
    Ok(mask)
}

unsafe fn entry_mask(entry: &RecommendedText) -> Result<u32, i32> {
    if entry.length == -1 {
        return Err(1);
    }
    let Some(value) = text(entry.value, entry.length) else {
        return Err(-1);
    };
    if is_blank(value) {
        return Err(1);
    }
    Ok(rule_bits(value))
}

fn is_blank(value: &[u16]) -> bool {
    value
        .iter()
        .all(|&unit| char::from_u32(unit as u32).is_some_and(is_cs_whitespace))
}

fn rule_bits(value: &[u16]) -> u32 {
    USED_RULES
        .iter()
        .enumerate()
        .fold(0, |mask, (index, &(key, _))| {
            if ordinal_equal(value, key) {
                mask | (1 << index)
            } else {
                mask
            }
        })
}

// Publish the mask only after all entries pass; never return partial permission.
#[no_mangle]
pub unsafe extern "C" fn spanky_recommended_profile(
    untrusted: u8,
    entries: *const RecommendedText,
    count: i32,
    keep_features: *mut u32,
) -> i32 {
    if keep_features.is_null() || !keep_features.is_aligned() {
        return -1;
    }
    *keep_features = 0;
    if untrusted > 1 {
        return -1;
    }
    if untrusted == 1 || count == -1 {
        return 1;
    }
    if count == 0 {
        return 0;
    }
    match profile_mask(entries, count) {
        Ok(mask) => {
            *keep_features = mask;
            0
        }
        Err(code) => code,
    }
}

fn decision(reason: u32, tier: u32) -> RecommendedDecision {
    RecommendedDecision {
        reason,
        tier,
        eligible: u32::from(matches!(tier, SAFE_TIER | REVALIDATE_TIER)),
    }
}

type Row = (bool, u32, u32);
type Presence = fn(&RecommendedInput) -> u8;
type Evidence = (Presence, &'static [&'static [u16]], u32);

// First matching row wins; every condition is pure, so the order is the rule.
fn first_row(rows: &[Row]) -> Option<RecommendedDecision> {
    rows.iter()
        .find(|&&(matched, _, _)| matched)
        .map(|&(_, reason, tier)| decision(reason, tier))
}

fn gate(input: &RecommendedInput) -> Option<RecommendedDecision> {
    first_row(&[
        (input.loaded == 0, NOT_LOADED, BLOCKED_TIER),
        (input.supported == 0, UNSUPPORTED, BLOCKED_TIER),
        (
            input.recommended == 0 || input.advanced == 1,
            MANUAL,
            MANUAL_TIER,
        ),
        (input.excluded == 1, EXCLUDED, CUSTOM_TIER),
    ])
}

struct Facts {
    hags: bool,
    trim: bool,
    network: bool,
}

impl Facts {
    fn of(id: &[u16], section: &[u16]) -> Self {
        Self {
            hags: id == wide(b"gpu.hags"),
            trim: id == wide(b"storage.trim"),
            network: section == wide(b"network"), // Ordinal, not IgnoreCase.
        }
    }
}

const LAPTOP_POWER_IDS: [&[u16]; 3] = [
    &wide(b"sys.powerthrottle"),
    &wide(b"sys.hibernation"),
    &wide(b"sys.faststartup"),
];

fn hardware_guard(
    input: &RecommendedInput,
    id: &[u16],
    facts: &Facts,
) -> Option<RecommendedDecision> {
    first_row(&[
        (
            (facts.hags || id.ends_with(&wide(b".hwaccel"))) && input.has_gpu == 0,
            NO_GPU,
            PROTECTED_TIER,
        ),
        (
            facts.hags && input.windows_build < 19041,
            HAGS_BUILD,
            BLOCKED_TIER,
        ),
        (
            facts.trim && input.has_storage == 0,
            NO_STORAGE,
            PROTECTED_TIER,
        ),
        (
            facts.network && input.has_network == 0,
            NO_NETWORK,
            PROTECTED_TIER,
        ),
        (
            input.is_laptop == 1 && LAPTOP_POWER_IDS.contains(&id),
            LAPTOP_POWER,
            PROTECTED_TIER,
        ),
    ])
}

// id was lowered with .NET ToLowerInvariant at the managed boundary. In
// particular used-feature needles remain CASE-SENSITIVE, unlike group.
fn used_feature(
    input: &RecommendedInput,
    id: &[u16],
    group: &[u16],
) -> Option<RecommendedDecision> {
    USED_RULES
        .iter()
        .enumerate()
        .find_map(|(index, &(key, needles))| {
            let kept = input.keep_features & (1 << index) != 0;
            let mentioned = needles.iter().any(|needle| contains(id, needle, false))
                || contains(group, key, true);
            (kept && mentioned).then(|| decision(USED_FEATURE + index as u32, PROTECTED_TIER))
        })
}

const EVIDENCE_RULES: [Evidence; 5] = [
    (|input| input.has_printer, PRINTER, DETECTED_PRINTER),
    (|input| input.has_bluetooth, BLUETOOTH, DETECTED_BLUETOOTH),
    (|input| input.has_camera, CAMERA, DETECTED_CAMERA),
    (|input| input.has_touch, TOUCH, DETECTED_TOUCH),
    (|input| input.is_laptop, BATTERY, DETECTED_BATTERY),
];

fn detected_use(
    input: &RecommendedInput,
    id: &[u16],
    group: &[u16],
) -> Option<RecommendedDecision> {
    EVIDENCE_RULES
        .iter()
        .find_map(|&(present, needles, reason)| {
            let detected = needles
                .iter()
                .any(|needle| contains(id, needle, true) || contains(group, needle, true));
            (present(input) == 1 && detected).then(|| decision(reason, AUTO_PROTECTED_TIER))
        })
}

// Keep even the redundant late rows: they record the original priority.
fn late_protection(input: &RecommendedInput, id: &[u16]) -> Option<RecommendedDecision> {
    first_row(&[
        (
            input.is_laptop == 1 && id == wide(b"sys.powerthrottle"),
            LAPTOP_HEAT,
            PROTECTED_TIER,
        ),
        (
            input.has_bluetooth == 1
                && (contains(id, &wide(b"bluetooth"), false) || contains(id, &wide(b"bth"), false)),
            BLUETOOTH_PRESENT,
            PROTECTED_TIER,
        ),
    ])
}

fn base_tier(input: &RecommendedInput) -> u32 {
    if input.tested == 1 {
        SAFE_TIER
    } else {
        REVALIDATE_TIER
    }
}

fn base_reason(input: &RecommendedInput, id: &[u16], facts: &Facts) -> u32 {
    let rows: [(bool, u32); 6] = [
        (id == wide(b"mem.compression"), MEMORY_COMPRESSION),
        (facts.hags, HAGS),
        (facts.trim, TRIM),
        (facts.network, NETWORK),
        (input.tested == 0, VERSION_MESSAGE),
        (input.is_laptop == 1, GENERAL_LAPTOP),
    ];
    rows.iter()
        .find(|&&(matched, _)| matched)
        .map_or(GENERAL, |&(_, reason)| reason)
}

fn evaluate(
    input: &RecommendedInput,
    id: &[u16],
    group: &[u16],
    section: &[u16],
) -> RecommendedDecision {
    if let Some(blocked) = gate(input) {
        return blocked;
    }
    let facts = Facts::of(id, section);
    if let Some(guarded) = hardware_guard(input, id, &facts) {
        return guarded;
    }
    if let Some(used) = used_feature(input, id, group) {
        return used;
    }
    if let Some(detected) = detected_use(input, id, group) {
        return detected;
    }
    if let Some(late) = late_protection(input, id) {
        return late;
    }
    decision(base_reason(input, id, &facts), base_tier(input))
}

// 1 = complete decision; -1 = invalid evidence. Output remains ineligible on
// error. All flags must be 0/1; the feature mask has exactly thirteen bits.
#[no_mangle]
pub unsafe extern "C" fn spanky_recommended_evaluate(
    input: *const RecommendedInput,
    id: *const u16,
    id_length: i32,
    group: *const u16,
    group_length: i32,
    section: *const u16,
    section_length: i32,
    output: *mut RecommendedDecision,
) -> i32 {
    if output.is_null() || !output.is_aligned() {
        return -1;
    }
    *output = RecommendedDecision::default();
    if input.is_null() || !input.is_aligned() {
        return -1;
    }
    let input = &*input;
    if input.keep_features & !((1 << USED_RULES.len()) - 1) != 0
        || [
            input.loaded,
            input.supported,
            input.tested,
            input.recommended,
            input.advanced,
            input.excluded,
            input.has_gpu,
            input.has_network,
            input.has_storage,
            input.is_laptop,
            input.has_printer,
            input.has_bluetooth,
            input.has_camera,
            input.has_touch,
        ]
        .iter()
        .any(|&flag| flag > 1)
    {
        return -1;
    }
    let (Some(id), Some(group), Some(section)) = (
        text(id, id_length),
        text(group, group_length),
        text(section, section_length),
    ) else {
        return -1;
    };
    *output = evaluate(input, id, group, section);
    1
}

#[cfg(test)]
mod tests;
