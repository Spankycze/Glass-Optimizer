//! Pure read-policy, strict BOM/Unicode decoding, and safe-preset exclusion
//! rules for `AiJournalSnapshotReadPolicy.cs` and `SafePresetProfileService.cs`
//! (Wave 12, ABI 0x000D9000).
//!
//! Kept strictly disjoint from `ai_journal.rs`.

use std::cmp::Ordering;
use std::collections::HashSet;
use std::panic::catch_unwind;

use crate::net_semantics::is_cs_whitespace;

const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;
const REJECTED_CACHE_TTL_TICKS: i64 = 150_000_000; // 15 seconds
const MAX_JOURNAL_FILE_BYTES: usize = 16 * 1024 * 1024;
const MAX_EXCLUSIONS_BYTES: usize = 1_048_576;
const MAX_TWEAK_ID_BYTES: usize = 4_096;

pub(crate) const JOURNAL_DECODE_OK: i32 = 0;
pub(crate) const JOURNAL_DECODE_BUFFER_TOO_SMALL: i32 = 1;
pub(crate) const JOURNAL_DECODE_MALFORMED_UNICODE: i32 = 2;

pub(crate) const PRESET_VALIDATE_OK: i32 = 0;
pub(crate) const PRESET_VALIDATE_INVALID_EXCLUSION: i32 = 1;

pub(crate) const PRESET_NORMALIZE_OK: i32 = 0;
pub(crate) const PRESET_NORMALIZE_BUFFER_TOO_SMALL: i32 = 1;

fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn decode_journal_bytes_strict(bytes: &[u8]) -> Option<String> {
    if bytes.len() >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0 && bytes[3] == 0 {
        return decode_utf32_strict(&bytes[4..], true);
    }
    if bytes.len() >= 4 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 0xFE && bytes[3] == 0xFF {
        return decode_utf32_strict(&bytes[4..], false);
    }
    if bytes.len() >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE {
        return decode_utf16_strict(&bytes[2..], true);
    }
    if bytes.len() >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF {
        return decode_utf16_strict(&bytes[2..], false);
    }
    let payload = if bytes.len() >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF {
        &bytes[3..]
    } else {
        bytes
    };
    std::str::from_utf8(payload).ok().map(str::to_owned)
}

fn decode_utf16_strict(payload: &[u8], little_endian: bool) -> Option<String> {
    if !payload.len().is_multiple_of(2) {
        return None;
    }
    let (chunks, _) = payload.as_chunks::<2>();
    let units = chunks.iter().map(|&arr| {
        if little_endian {
            u16::from_le_bytes(arr)
        } else {
            u16::from_be_bytes(arr)
        }
    });
    let mut out = String::with_capacity(chunks.len());
    for decoded in char::decode_utf16(units) {
        let ch = decoded.ok()?;
        out.push(ch);
    }
    Some(out)
}

fn decode_utf32_strict(payload: &[u8], little_endian: bool) -> Option<String> {
    if !payload.len().is_multiple_of(4) {
        return None;
    }
    let (chunks, _) = payload.as_chunks::<4>();
    let mut out = String::with_capacity(chunks.len());
    for &arr in chunks {
        let code_point = if little_endian {
            u32::from_le_bytes(arr)
        } else {
            u32::from_be_bytes(arr)
        };
        let ch = char::from_u32(code_point)?;
        out.push(ch);
    }
    Some(out)
}

/// Uppercase-folded UTF-16 code-unit key matching .NET `StringComparer.OrdinalIgnoreCase`.
fn ordinal_ignore_case_key(s: &str) -> Vec<u16> {
    let mut key = Vec::with_capacity(s.len());
    for ch in s.chars() {
        if ch.is_ascii() {
            key.push(ch.to_ascii_uppercase() as u16);
        } else {
            for upper in ch.to_uppercase() {
                let mut buf = [0u16; 2];
                key.extend_from_slice(upper.encode_utf16(&mut buf));
            }
        }
    }
    key
}

fn eq_ordinal_ignore_case(a: &str, b: &str) -> bool {
    if a.is_ascii() && b.is_ascii() {
        return a.eq_ignore_ascii_case(b);
    }
    ordinal_ignore_case_key(a) == ordinal_ignore_case_key(b)
}

fn cmp_ordinal_ignore_case(a: &str, b: &str) -> Ordering {
    if a.is_ascii() && b.is_ascii() {
        let iter = a
            .bytes()
            .map(|x| x.to_ascii_uppercase())
            .cmp(b.bytes().map(|x| x.to_ascii_uppercase()));
        return iter;
    }
    ordinal_ignore_case_key(a).cmp(&ordinal_ignore_case_key(b))
}

fn split_items<'a>(text: &'a str, item_count: usize) -> Option<Vec<&'a str>> {
    if item_count == 0 {
        return if text.is_empty() {
            Some(Vec::new())
        } else {
            None
        };
    }
    let items: Vec<&'a str> = text.split('\n').collect();
    if items.len() != item_count {
        return None;
    }
    Some(items)
}

#[no_mangle]
pub extern "C" fn spanky_ai_journal_can_reuse_rejected(
    stamps_equal: u8,
    last_attempt_ticks: i64,
    now_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        let Some(equal) = flag(stamps_equal) else {
            return -1;
        };
        if !(0..=MAX_DATE_TICKS).contains(&last_attempt_ticks)
            || !(0..=MAX_DATE_TICKS).contains(&now_ticks)
        {
            return -1;
        }
        i32::from(
            equal
                && now_ticks >= last_attempt_ticks
                && (now_ticks - last_attempt_ticks) < REJECTED_CACHE_TTL_TICKS,
        )
    })
    .unwrap_or(-1)
}

/// # Safety
/// `input` must be valid for `input_len` readable bytes when `input_len > 0`;
/// `out_utf8` must be valid for `out_cap` writable bytes when non-null;
/// `out_len` must be non-null and aligned for `usize`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_journal_decode_strict_utf8(
    input: *const u8,
    input_len: usize,
    out_utf8: *mut u8,
    out_cap: usize,
    out_len: *mut usize,
) -> i32 {
    catch_unwind(|| {
        if out_len.is_null() || !out_len.is_aligned() || input_len > MAX_JOURNAL_FILE_BYTES {
            return -1;
        }
        if input_len > 0 && input.is_null() {
            return -1;
        }
        // SAFETY: `input` is non-null when `input_len > 0` and valid for `input_len` bytes.
        let bytes = if input_len == 0 {
            &[][..]
        } else {
            unsafe { std::slice::from_raw_parts(input, input_len) }
        };

        let Some(decoded) = decode_journal_bytes_strict(bytes) else {
            // SAFETY: `out_len` is verified non-null and aligned.
            unsafe {
                *out_len = 0;
            }
            return JOURNAL_DECODE_MALFORMED_UNICODE;
        };

        let required = decoded.len();
        // SAFETY: `out_len` is verified non-null and aligned.
        unsafe {
            *out_len = required;
        }
        if required == 0 {
            return JOURNAL_DECODE_OK;
        }
        if out_utf8.is_null() || out_cap < required {
            return JOURNAL_DECODE_BUFFER_TOO_SMALL;
        }
        // SAFETY: `out_utf8` is non-null and has at least `required` writable bytes.
        unsafe {
            std::ptr::copy_nonoverlapping(decoded.as_ptr(), out_utf8, required);
        }
        JOURNAL_DECODE_OK
    })
    .unwrap_or(-1)
}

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

#[cfg(test)]
mod tests {
    use super::*;

    fn decode_via_ffi(input: &[u8]) -> (i32, String) {
        let mut out_len = 0usize;
        let first = unsafe {
            spanky_ai_journal_decode_strict_utf8(
                input.as_ptr(),
                input.len(),
                std::ptr::null_mut(),
                0,
                &mut out_len,
            )
        };
        if first == JOURNAL_DECODE_OK && out_len == 0 {
            return (JOURNAL_DECODE_OK, String::new());
        }
        if first != JOURNAL_DECODE_BUFFER_TOO_SMALL {
            return (first, String::new());
        }
        let mut buf = vec![0u8; out_len];
        let second = unsafe {
            spanky_ai_journal_decode_strict_utf8(
                input.as_ptr(),
                input.len(),
                buf.as_mut_ptr(),
                buf.len(),
                &mut out_len,
            )
        };
        let text = String::from_utf8(buf[..out_len].to_vec()).unwrap_or_default();
        (second, text)
    }

    #[test]
    fn can_reuse_rejected_enforces_stamp_equality_monotonic_clock_and_15s_ttl() {
        let t0 = 639_000_000_000_000_000i64;
        assert_eq!(spanky_ai_journal_can_reuse_rejected(1, t0, t0), 1);
        assert_eq!(
            spanky_ai_journal_can_reuse_rejected(1, t0, t0 + REJECTED_CACHE_TTL_TICKS - 1),
            1
        );
        assert_eq!(
            spanky_ai_journal_can_reuse_rejected(1, t0, t0 + REJECTED_CACHE_TTL_TICKS),
            0
        );
        assert_eq!(spanky_ai_journal_can_reuse_rejected(1, t0, t0 - 1), 0);
        assert_eq!(spanky_ai_journal_can_reuse_rejected(0, t0, t0), 0);
        assert_eq!(spanky_ai_journal_can_reuse_rejected(2, t0, t0), -1);
    }

    #[test]
    fn strict_journal_decode_accepts_all_valid_boms_and_rejects_malformed() {
        let fixture = "[\"služba\"]";
        let utf8 = fixture.as_bytes().to_vec();
        let mut utf8_bom = vec![0xEF, 0xBB, 0xBF];
        utf8_bom.extend_from_slice(&utf8);

        let mut utf16_le = vec![0xFF, 0xFE];
        let mut utf16_be = vec![0xFE, 0xFF];
        for unit in fixture.encode_utf16() {
            utf16_le.extend_from_slice(&unit.to_le_bytes());
            utf16_be.extend_from_slice(&unit.to_be_bytes());
        }

        let mut utf32_le = vec![0xFF, 0xFE, 0, 0];
        let mut utf32_be = vec![0, 0, 0xFE, 0xFF];
        for ch in fixture.chars() {
            let cp = ch as u32;
            utf32_le.extend_from_slice(&cp.to_le_bytes());
            utf32_be.extend_from_slice(&cp.to_be_bytes());
        }

        for valid in [utf8, utf8_bom, utf16_le, utf16_be, utf32_le, utf32_be] {
            let (rc, decoded) = decode_via_ffi(&valid);
            assert_eq!(rc, JOURNAL_DECODE_OK);
            assert_eq!(decoded, fixture);
        }

        // Empty and BOM-only inputs decode cleanly to empty string.
        assert_eq!(decode_via_ffi(&[]), (JOURNAL_DECODE_OK, String::new()));
        assert_eq!(
            decode_via_ffi(&[0xEF, 0xBB, 0xBF]),
            (JOURNAL_DECODE_OK, String::new())
        );

        let malformed: &[&[u8]] = &[
            &[0x5B, 0x22, 0xC3, 0x28, 0x22, 0x5D],       // utf8 invalid continuation
            &[0x5B, 0xE2, 0x82],                         // utf8 truncated
            &[0xFF, 0xFE, 0x00, 0xD8],                   // utf16-le orphan surrogate
            &[0xFE, 0xFF, 0xD8, 0x00],                   // utf16-be orphan surrogate
            &[0xFF, 0xFE, 0x41],                         // utf16-le odd trailing byte
            &[0xFF, 0xFE, 0, 0, 0, 0, 0x11, 0],          // utf32-le > 0x10FFFF
            &[0, 0, 0xFE, 0xFF, 0, 0x11, 0, 0],          // utf32-be > 0x10FFFF
            &[0xFF, 0xFE, 0, 0, 0x00, 0xD8, 0, 0],       // utf32-le surrogate
            &[0xFF, 0xFE, 0, 0, 0x5B],                   // utf32-le truncated
        ];
        for bad in malformed {
            let (rc, _) = decode_via_ffi(bad);
            assert_eq!(rc, JOURNAL_DECODE_MALFORMED_UNICODE);
        }
    }

    #[test]
    fn safe_preset_allows_validates_and_normalizes_with_ordinal_ignore_case() {
        let excl = "sys.telemetry\ngpu.hags";
        let id_match = "SYS.TELEMETRY";
        let id_other = "net.rss";
        assert_eq!(
            unsafe {
                spanky_safe_preset_allows_utf8(
                    0,
                    1,
                    excl.as_ptr(),
                    excl.len(),
                    2,
                    id_match.as_ptr(),
                    id_match.len(),
                )
            },
            0
        );
        assert_eq!(
            unsafe {
                spanky_safe_preset_allows_utf8(
                    0,
                    1,
                    excl.as_ptr(),
                    excl.len(),
                    2,
                    id_other.as_ptr(),
                    id_other.len(),
                )
            },
            1
        );
        // Untrusted profile blocks everything.
        assert_eq!(
            unsafe {
                spanky_safe_preset_allows_utf8(
                    1,
                    1,
                    excl.as_ptr(),
                    excl.len(),
                    2,
                    id_other.as_ptr(),
                    id_other.len(),
                )
            },
            0
        );

        // Validation: empty list ok, whitespace or empty item rejected.
        assert_eq!(
            unsafe { spanky_safe_preset_validate_exclusions_utf8(std::ptr::null(), 0, 0) },
            PRESET_VALIDATE_OK
        );
        assert_eq!(
            unsafe { spanky_safe_preset_validate_exclusions_utf8(excl.as_ptr(), excl.len(), 2) },
            PRESET_VALIDATE_OK
        );
        let blank_item = "sys.telemetry\n   ";
        assert_eq!(
            unsafe {
                spanky_safe_preset_validate_exclusions_utf8(
                    blank_item.as_ptr(),
                    blank_item.len(),
                    2,
                )
            },
            PRESET_VALIDATE_INVALID_EXCLUSION
        );
        assert_eq!(
            unsafe { spanky_safe_preset_validate_exclusions_utf8(std::ptr::null(), 0, 1) },
            PRESET_VALIDATE_INVALID_EXCLUSION
        );

        // Normalization: deduplicate case-insensitively and sort by OrdinalIgnoreCase
        // (letters before '_' because uppercase ASCII 'A'..'Z' < '_').
        let raw = "z_item\n_under\na_item\nA_ITEM\nB_item";
        let mut out_len = 0usize;
        assert_eq!(
            unsafe {
                spanky_safe_preset_normalize_exclusions_utf8(
                    raw.as_ptr(),
                    raw.len(),
                    5,
                    std::ptr::null_mut(),
                    0,
                    &mut out_len,
                )
            },
            PRESET_NORMALIZE_BUFFER_TOO_SMALL
        );
        let mut out_buf = vec![0u8; out_len];
        assert_eq!(
            unsafe {
                spanky_safe_preset_normalize_exclusions_utf8(
                    raw.as_ptr(),
                    raw.len(),
                    5,
                    out_buf.as_mut_ptr(),
                    out_buf.len(),
                    &mut out_len,
                )
            },
            PRESET_NORMALIZE_OK
        );
        let normalized = std::str::from_utf8(&out_buf[..out_len]).unwrap_or("");
        assert_eq!(normalized, "a_item\nB_item\nz_item\n_under");
    }
}
