use super::journal::*;
use super::ordinal::*;
use super::*;

/// # Safety
/// `exclusions_utf8` and `tweak_id_utf8` must be valid for their respective
/// byte lengths whenever those lengths are non-zero.
#[no_mangle]
pub unsafe extern "C" fn spanky_safe_preset_allows_utf8(
    is_untrusted: u8,
    has_exclusions: u8,
    exclusions_utf8: *const u8,
    exclusions_len: usize,
    item_count: i32,
    tweak_id_utf8: *const u8,
    tweak_id_len: usize,
) -> i32 {
    catch_unwind(|| {
        let Some(untrusted) = flag(is_untrusted) else {
            return -1;
        };
        let Some(has_excl) = flag(has_exclusions) else {
            return -1;
        };
        if item_count < 0
            || exclusions_len > MAX_EXCLUSIONS_BYTES
            || tweak_id_len > MAX_TWEAK_ID_BYTES
        {
            return -1;
        }
        if untrusted || !has_excl {
            return 0;
        }
        if (exclusions_len > 0 && exclusions_utf8.is_null())
            || (tweak_id_len > 0 && tweak_id_utf8.is_null())
        {
            return -1;
        }

        // SAFETY: pointers are verified non-null whenever their lengths are non-zero.
        let excl_bytes = if exclusions_len == 0 {
            &[][..]
        } else {
            unsafe { std::slice::from_raw_parts(exclusions_utf8, exclusions_len) }
        };
        let id_bytes = if tweak_id_len == 0 {
            &[][..]
        } else {
            unsafe { std::slice::from_raw_parts(tweak_id_utf8, tweak_id_len) }
        };

        let Ok(excl_text) = std::str::from_utf8(excl_bytes) else {
            return -1;
        };
        let Ok(tweak_id) = std::str::from_utf8(id_bytes) else {
            return -1;
        };
        let Some(items) = split_items(excl_text, item_count as usize) else {
            return -1;
        };

        let excluded = items
            .into_iter()
            .any(|item| eq_ordinal_ignore_case(item, tweak_id));
        i32::from(!excluded)
    })
    .unwrap_or(-1)
}

/// # Safety
/// `exclusions_utf8` must be valid for `exclusions_len` readable bytes when `exclusions_len > 0`.
#[no_mangle]
pub unsafe extern "C" fn spanky_safe_preset_validate_exclusions_utf8(
    exclusions_utf8: *const u8,
    exclusions_len: usize,
    item_count: i32,
) -> i32 {
    catch_unwind(|| {
        if item_count < 0 || exclusions_len > MAX_EXCLUSIONS_BYTES {
            return -1;
        }
        if exclusions_len > 0 && exclusions_utf8.is_null() {
            return -1;
        }
        // SAFETY: pointer is verified non-null whenever `exclusions_len > 0`.
        let excl_bytes = if exclusions_len == 0 {
            &[][..]
        } else {
            unsafe { std::slice::from_raw_parts(exclusions_utf8, exclusions_len) }
        };
        let Ok(excl_text) = std::str::from_utf8(excl_bytes) else {
            return -1;
        };
        let Some(items) = split_items(excl_text, item_count as usize) else {
            return -1;
        };

        let any_invalid = items
            .into_iter()
            .any(|item| item.is_empty() || item.chars().all(is_cs_whitespace));
        if any_invalid {
            PRESET_VALIDATE_INVALID_EXCLUSION
        } else {
            PRESET_VALIDATE_OK
        }
    })
    .unwrap_or(-1)
}

/// # Safety
/// `exclusions_utf8` must be valid for `exclusions_len` readable bytes when non-zero;
/// `out_utf8` must be valid for `out_cap` writable bytes when non-null;
/// `out_len` must be non-null and aligned for `usize`.
#[no_mangle]
pub unsafe extern "C" fn spanky_safe_preset_normalize_exclusions_utf8(
    exclusions_utf8: *const u8,
    exclusions_len: usize,
    item_count: i32,
    out_utf8: *mut u8,
    out_cap: usize,
    out_len: *mut usize,
) -> i32 {
    catch_unwind(|| {
        if out_len.is_null()
            || !out_len.is_aligned()
            || item_count < 0
            || exclusions_len > MAX_EXCLUSIONS_BYTES
        {
            return -1;
        }
        if exclusions_len > 0 && exclusions_utf8.is_null() {
            return -1;
        }
        // SAFETY: pointer is verified non-null whenever `exclusions_len > 0`.
        let excl_bytes = if exclusions_len == 0 {
            &[][..]
        } else {
            unsafe { std::slice::from_raw_parts(exclusions_utf8, exclusions_len) }
        };
        let Ok(excl_text) = std::str::from_utf8(excl_bytes) else {
            return -1;
        };
        let Some(items) = split_items(excl_text, item_count as usize) else {
            return -1;
        };

        let mut seen: HashSet<Vec<u16>> = HashSet::with_capacity(items.len());
        let mut unique: Vec<&str> = Vec::with_capacity(items.len());
        for item in items {
            if seen.insert(ordinal_ignore_case_key(item)) {
                unique.push(item);
            }
        }
        unique.sort_by(|a, b| cmp_ordinal_ignore_case(a, b));

        let joined = unique.join("\n");
        let required = joined.len();
        // SAFETY: `out_len` is verified non-null and aligned.
        unsafe {
            *out_len = required;
        }
        if required == 0 {
            return PRESET_NORMALIZE_OK;
        }
        if out_utf8.is_null() || out_cap < required {
            return PRESET_NORMALIZE_BUFFER_TOO_SMALL;
        }
        // SAFETY: `out_utf8` is non-null and has at least `required` writable bytes.
        unsafe {
            std::ptr::copy_nonoverlapping(joined.as_ptr(), out_utf8, required);
        }
        PRESET_NORMALIZE_OK
    })
    .unwrap_or(-1)
}
