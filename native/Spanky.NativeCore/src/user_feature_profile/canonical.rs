//! Canonical feature key ordering: dedupe (first occurrence wins) and sort with
//! the exact .NET `StringComparer.OrdinalIgnoreCase` ASCII semantics.

use std::collections::HashSet;
use std::panic::{catch_unwind, AssertUnwindSafe};

use super::keys::{is_ascii_whitespace, to_ascii_upper};

/// Return codes for [`spanky_user_profile_canonicalize_keys`].
pub const PROFILE_CANON_FALLBACK: isize = -1;
pub const PROFILE_CANON_INVALID_KEY: isize = -2;

/// Deduplicates (preserving first occurrence) and sorts feature keys using exact
/// .NET `StringComparer.OrdinalIgnoreCase` ASCII semantics (uppercase folding),
/// rejecting any empty/whitespace key.
///
/// Writes surviving original indices into `out_indices`.
/// Returns:
/// - `>= 0`: count of canonical keys written to `out_indices`
/// - `PROFILE_CANON_INVALID_KEY` (`-2`): at least one key is null, empty, or whitespace
/// - `PROFILE_CANON_FALLBACK` (`-1`): non-ASCII key present or invalid buffers (defer to CLR)
///
/// # Safety
/// `buf`, when `buf_len > 0`, must be readable for `buf_len` units.
/// `offsets` and `lengths`, when `count > 0`, must be readable for `count` elements.
/// `out_indices`, when `out_cap > 0`, must be writable for `out_cap` elements.
#[no_mangle]
pub unsafe extern "C" fn spanky_user_profile_canonicalize_keys(
    buf: *const u16,
    buf_len: usize,
    offsets: *const i32,
    lengths: *const i32,
    count: usize,
    out_indices: *mut i32,
    out_cap: usize,
) -> isize {
    catch_unwind(AssertUnwindSafe(|| {
        if count == 0 {
            return 0;
        }
        if offsets.is_null()
            || lengths.is_null()
            || out_indices.is_null()
            || out_cap < count
            || i32::try_from(count).is_err()
        {
            return PROFILE_CANON_FALLBACK;
        }
        if buf_len > 0 && buf.is_null() {
            return PROFILE_CANON_FALLBACK;
        }

        let data: &[u16] = if buf_len == 0 {
            &[]
        } else {
            std::slice::from_raw_parts(buf, buf_len)
        };
        let offs = std::slice::from_raw_parts(offsets, count);
        let lens = std::slice::from_raw_parts(lengths, count);

        let mut seen: HashSet<Vec<u8>> = HashSet::with_capacity(count);
        let mut kept: Vec<(i32, Vec<u8>)> = Vec::with_capacity(count);

        for i in 0..count {
            if lens[i] < 0 {
                return PROFILE_CANON_INVALID_KEY;
            }
            let Ok(off) = usize::try_from(offs[i]) else {
                return PROFILE_CANON_FALLBACK;
            };
            let Ok(len) = usize::try_from(lens[i]) else {
                return PROFILE_CANON_FALLBACK;
            };
            let Some(end) = off.checked_add(len) else {
                return PROFILE_CANON_FALLBACK;
            };
            if end > data.len() {
                return PROFILE_CANON_FALLBACK;
            }
            let slice = &data[off..end];
            if !slice.iter().all(|&u| u < 0x0080) {
                return PROFILE_CANON_FALLBACK;
            }
            if !slice.iter().any(|&u| !is_ascii_whitespace(u)) {
                return PROFILE_CANON_INVALID_KEY;
            }

            let mut upper = Vec::with_capacity(slice.len());
            for &u in slice {
                upper.push(to_ascii_upper(u) as u8);
            }
            if seen.insert(upper.clone()) {
                let Ok(idx) = i32::try_from(i) else {
                    return PROFILE_CANON_FALLBACK;
                };
                kept.push((idx, upper));
            }
        }

        // Exact .NET StringComparer.OrdinalIgnoreCase ordering on ASCII uses uppercase code points.
        kept.sort_by(|a, b| a.1.cmp(&b.1));
        for (pos, (orig_idx, _)) in kept.iter().enumerate() {
            *out_indices.add(pos) = *orig_idx;
        }
        isize::try_from(kept.len()).unwrap_or(PROFILE_CANON_FALLBACK)
    }))
    .unwrap_or(PROFILE_CANON_FALLBACK)
}
