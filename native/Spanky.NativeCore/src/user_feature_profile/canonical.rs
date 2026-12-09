use super::keys::units_or_empty;
use super::*;

/// The packed arguments of one canonicalisation call, kept together so the
/// checks that turn them into slices read as one step.
struct PackedCanonical {
    buf: *const u16,
    buf_len: usize,
    offsets: *const i32,
    lengths: *const i32,
    count: usize,
    out_indices: *mut i32,
    out_cap: usize,
}

/// The slices one call reads, once its arguments are known to be usable.
struct CanonicalInput<'a> {
    data: &'a [u16],
    offsets: &'a [i32],
    lengths: &'a [i32],
}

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
    let request = PackedCanonical {
        buf,
        buf_len,
        offsets,
        lengths,
        count,
        out_indices,
        out_cap,
    };
    catch_unwind(AssertUnwindSafe(|| canonicalize(&request))).unwrap_or(PROFILE_CANON_FALLBACK)
}

/// The canonicalisation itself: one key at a time, then the sorted index list.
unsafe fn canonicalize(request: &PackedCanonical) -> isize {
    if request.count == 0 {
        return 0;
    }
    let Some(input) = canonical_input(request) else {
        return PROFILE_CANON_FALLBACK;
    };
    let mut seen: HashSet<Vec<u8>> = HashSet::with_capacity(request.count);
    let mut kept: Vec<(i32, Vec<u8>)> = Vec::with_capacity(request.count);
    for index in 0..request.count {
        let upper = match canonical_key(input.data, input.offsets[index], input.lengths[index]) {
            Ok(upper) => upper,
            Err(answer) => return answer,
        };
        if seen.insert(upper.clone()) {
            // The count fits `i32` (checked above), so the index does too.
            kept.push((index as i32, upper));
        }
    }
    // Exact .NET StringComparer.OrdinalIgnoreCase ordering on ASCII uses uppercase
    // code points, which is the order the folded bytes already carry.
    kept.sort_by(|left, right| left.1.cmp(&right.1));
    for (position, (original, _)) in kept.iter().enumerate() {
        *request.out_indices.add(position) = *original;
    }
    isize::try_from(kept.len()).unwrap_or(PROFILE_CANON_FALLBACK)
}

/// The call's slices, or `None` when the arguments cannot be honoured at all.
///
/// # Safety
/// The pointers must be readable for the lengths the caller passed once the
/// checks in this function accepted them.
unsafe fn canonical_input<'a>(request: &PackedCanonical) -> Option<CanonicalInput<'a>> {
    if request.offsets.is_null()
        || request.lengths.is_null()
        || request.out_indices.is_null()
        || request.out_cap < request.count
        || i32::try_from(request.count).is_err()
        || (request.buf_len > 0 && request.buf.is_null())
    {
        return None;
    }
    Some(CanonicalInput {
        data: units_or_empty(request.buf, request.buf_len),
        offsets: std::slice::from_raw_parts(request.offsets, request.count),
        lengths: std::slice::from_raw_parts(request.lengths, request.count),
    })
}

/// One key folded to the bytes .NET compares with, or the refusal the whole call
/// answers with. A key that is only whitespace is invalid; a key this build
/// cannot fold exactly defers to the CLR.
pub(super) fn canonical_key(data: &[u16], offset: i32, length: i32) -> Result<Vec<u8>, isize> {
    if length < 0 {
        return Err(PROFILE_CANON_INVALID_KEY);
    }
    let Ok(offset) = usize::try_from(offset) else {
        return Err(PROFILE_CANON_FALLBACK);
    };
    let Ok(length) = usize::try_from(length) else {
        return Err(PROFILE_CANON_FALLBACK);
    };
    let Some(end) = offset.checked_add(length) else {
        return Err(PROFILE_CANON_FALLBACK);
    };
    if end > data.len() {
        return Err(PROFILE_CANON_FALLBACK);
    }
    let slice = &data[offset..end];
    if !slice.iter().all(|&unit| unit < 0x0080) {
        return Err(PROFILE_CANON_FALLBACK);
    }
    if !slice.iter().any(|&unit| !is_ascii_whitespace(unit)) {
        return Err(PROFILE_CANON_INVALID_KEY);
    }
    Ok(fold_key(slice))
}

/// The key folded to the uppercase ASCII bytes the ordinal comparison reads.
pub(super) fn fold_key(slice: &[u16]) -> Vec<u8> {
    slice
        .iter()
        .map(|&unit| to_ascii_upper(unit) as u8)
        .collect()
}
