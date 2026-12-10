use super::*;
use super::part1::*;

/// The remaining branches, in the managed order: the confirmed service-grouping
/// tweak, then "any override is drift", then the numeric defaults, then the
/// textual bad value or threshold.
pub(super) fn scoped_verdict(found: &'static Rule, text: &[u16]) -> Option<bool> {
    if found.name == "SvcHostSplitThresholdInKB" {
        // Only undo the confirmed 0xFFFFFFFF tweak, not a normal Windows value.
        return Some(decimal_i32(text)? == -1);
    }
    if found.any_override {
        return Some(true);
    }
    if matches!(
        found.group,
        Group::GpuPriority | Group::MmcssDefaults | Group::MemoryDefaults
    ) {
        let expected = match found.group {
            Group::GpuPriority => 8,
            Group::MmcssDefaults => 20,
            _ => 0,
        };
        return Some(decimal_i32(text)? != expected);
    }
    let trimmed = trim(text);
    if let Some(bad) = found.bad_value {
        return Some(equals_ordinal(trimmed, bad));
    }
    if let Some(at_most) = found.bad_at_most {
        return Some(match integer_text(trimmed) {
            Some(value) => (0..=at_most).contains(&value),
            None => false,
        });
    }
    Some(false)
}

/// The canonical decimal `Convert.ToString` produces for a `REG_DWORD`: an
/// optional minus and digits, nothing else.
pub(super) fn decimal_i32(units: &[u16]) -> Option<i32> {
    parse(units, false, false)
}

/// `int.TryParse` with `NumberStyles.Integer` over text that was already
/// trimmed: an optional sign and digits, leading zeros allowed, an
/// out-of-range text failing rather than wrapping.
pub(super) fn integer_text(units: &[u16]) -> Option<i32> {
    parse(units, true, true)
}

pub(super) fn parse(units: &[u16], allow_plus: bool, allow_leading_zeros: bool) -> Option<i32> {
    if units.is_empty() {
        return None;
    }
    let (negative, digits) = match units[0] {
        MINUS => (true, &units[1..]),
        PLUS if allow_plus => (false, &units[1..]),
        _ => (false, units),
    };
    if digits.is_empty()
        || digits
            .iter()
            .any(|&unit| !(DIGIT_ZERO..=DIGIT_NINE).contains(&unit))
    {
        return None;
    }
    if !allow_leading_zeros && digits.len() > 1 && digits[0] == DIGIT_ZERO {
        return None;
    }
    let limit: i64 = if negative {
        2_147_483_648
    } else {
        2_147_483_647
    };
    let mut value: i64 = 0;
    for &unit in digits {
        value = value * 10 + i64::from(unit - DIGIT_ZERO);
        if value > limit {
            return None;
        }
    }
    i32::try_from(if negative { -value } else { value }).ok()
}
