use super::*;
use super::part1::*;

// id was lowered with .NET ToLowerInvariant at the managed boundary. In
// particular used-feature needles remain CASE-SENSITIVE, unlike group.
pub(super) fn used_feature(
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

pub(super) fn detected_use(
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
pub(super) fn late_protection(input: &RecommendedInput, id: &[u16]) -> Option<RecommendedDecision> {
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

pub(super) fn base_tier(input: &RecommendedInput) -> u32 {
    if input.tested == 1 {
        SAFE_TIER
    } else {
        REVALIDATE_TIER
    }
}

pub(super) fn base_reason(input: &RecommendedInput, id: &[u16], facts: &Facts) -> u32 {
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

pub(super) fn evaluate(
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
