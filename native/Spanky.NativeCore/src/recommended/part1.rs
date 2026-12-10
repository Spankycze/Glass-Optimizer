use super::*;

pub(super) unsafe fn text<'a>(value: *const u16, length: i32) -> Option<&'a [u16]> {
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

pub(super) fn contains(value: &[u16], needle: &[u16], ignore_case: bool) -> bool {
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
pub(super) unsafe fn profile_mask(entries: *const RecommendedText, count: i32) -> Result<u32, i32> {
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

pub(super) unsafe fn entry_mask(entry: &RecommendedText) -> Result<u32, i32> {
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

pub(super) fn is_blank(value: &[u16]) -> bool {
    value
        .iter()
        .all(|&unit| char::from_u32(unit as u32).is_some_and(is_cs_whitespace))
}

pub(super) fn rule_bits(value: &[u16]) -> u32 {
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

pub(super) fn decision(reason: u32, tier: u32) -> RecommendedDecision {
    RecommendedDecision {
        reason,
        tier,
        eligible: u32::from(matches!(tier, SAFE_TIER | REVALIDATE_TIER)),
    }
}

// First matching row wins; every condition is pure, so the order is the rule.
pub(super) fn first_row(rows: &[Row]) -> Option<RecommendedDecision> {
    rows.iter()
        .find(|&&(matched, _, _)| matched)
        .map(|&(_, reason, tier)| decision(reason, tier))
}

pub(super) fn gate(input: &RecommendedInput) -> Option<RecommendedDecision> {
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

impl Facts {
    pub(super) fn of(id: &[u16], section: &[u16]) -> Self {
        Self {
            hags: id == wide(b"gpu.hags"),
            trim: id == wide(b"storage.trim"),
            network: section == wide(b"network"), // Ordinal, not IgnoreCase.
        }
    }
}

pub(super) fn hardware_guard(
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
