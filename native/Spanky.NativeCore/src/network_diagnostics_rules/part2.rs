use super::*;
use super::part1::*;

// ============================================================================
// FFI Exports (ABI 0x000D9000)
// ============================================================================

/// Returns `1` if the network transition cache entry is fresh, `0` if stale/absent,
/// or `-1` on invalid TTL or panic.
#[no_mangle]
pub extern "C" fn spanky_net_transition_cache_fresh(
    has_cache: u8,
    cache_at_ticks: i64,
    now_ticks: i64,
    ttl_ticks: i64,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        match cache_fresh_pure(has_cache != 0, cache_at_ticks, now_ticks, ttl_ticks) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    }))
    .unwrap_or(-1)
}

/// Returns `1` if a network transition snapshot is eligible for memory/persistent cache,
/// `0` if not, or `-1` on over-limit string or panic.
///
/// # Safety
/// `stdout_text` may be null (treated as empty) or a NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_net_transition_is_snapshot_cacheable(
    success: u8,
    stdout_text: *const u16,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if success == 0 || stdout_text.is_null() {
            return 0;
        }
        let Some(units) = read_bounded_utf16_units(stdout_text, TOOL_OUTPUT_LIMIT) else {
            return -1;
        };
        i32::from(is_snapshot_cacheable_units(true, &units))
    }))
    .unwrap_or(-1)
}

/// Extracts the first characteristic non-volatile line from `standalone_stdout` and checks
/// whether `batch_stdout` contains it (case-insensitive).
///
/// Return values:
/// - `1` (`NET_PARITY_MATCH`): marker found and matched in `batch_stdout`.
/// - `0` (`NET_PARITY_NO_MARKER`): no qualifying marker found in `standalone_stdout`.
/// - `2` (`NET_PARITY_MISMATCH`): marker found but missing from `batch_stdout`; if `marker_buf`
///   is non-null and `marker_cap > 0`, copies as many UTF-8 bytes as fit (on a UTF-8 char
///   boundary) and writes the copied byte count to `out_marker_len`.
/// - `-1`: invalid pointer / over-limit / panic.
///
/// # Safety
/// `standalone_stdout` and `batch_stdout` must be NUL-terminated UTF-16 strings.
/// `marker_buf` must be writable for `marker_cap` bytes unless null.
/// `out_marker_len` must be aligned and writable unless null.
#[no_mangle]
pub unsafe extern "C" fn spanky_net_transition_check_batch_parity(
    standalone_stdout: *const u16,
    batch_stdout: *const u16,
    marker_buf: *mut u8,
    marker_cap: usize,
    out_marker_len: *mut usize,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if standalone_stdout.is_null() || batch_stdout.is_null() {
            return -1;
        }
        if !out_marker_len.is_null() {
            if !out_marker_len.is_aligned() {
                return -1;
            }
            *out_marker_len = 0;
        }
        let Some(standalone_units) = read_bounded_utf16_units(standalone_stdout, TOOL_OUTPUT_LIMIT)
        else {
            return -1;
        };
        let Some(batch_units) = read_bounded_utf16_units(batch_stdout, TOOL_OUTPUT_LIMIT) else {
            return -1;
        };
        let (code, maybe_marker) = check_batch_parity_units(&standalone_units, &batch_units);
        if code == NET_PARITY_MISMATCH {
            if let Some(marker) = maybe_marker {
                if !marker_buf.is_null() && marker_cap > 0 {
                    let bytes = marker.as_bytes();
                    let mut copy_len = bytes.len().min(marker_cap);
                    while copy_len > 0 && !marker.is_char_boundary(copy_len) {
                        copy_len -= 1;
                    }
                    if copy_len > 0 {
                        std::ptr::copy_nonoverlapping(bytes.as_ptr(), marker_buf, copy_len);
                    }
                    if !out_marker_len.is_null() {
                        *out_marker_len = copy_len;
                    }
                }
            }
        }
        code
    }))
    .unwrap_or(-1)
}

/// Computes `average_ms`, `p95_ms`, and `jitter_ms` for a bufferbloat phase.
///
/// Returns `1` on success or `-1` on invalid buffers/arguments or panic.
///
/// # Safety
/// `values` must be aligned and readable for `count` entries unless `count == 0`.
/// `result` must be aligned and writable and must not overlap `values`.
#[no_mangle]
pub unsafe extern "C" fn spanky_bufferbloat_phase_stats(
    values: *const f64,
    count: u32,
    result: *mut BufferbloatPhaseStatsFfi,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if result.is_null() || !result.is_aligned() || count > MAX_BUFFERBLOAT_SAMPLES {
            return -1;
        }
        if count > 0 && (values.is_null() || !values.is_aligned()) {
            return -1;
        }
        let samples = if count == 0 {
            &[]
        } else {
            std::slice::from_raw_parts(values, count as usize)
        };
        let Some(stats) = compute_bufferbloat_phase_stats(samples) else {
            return -1;
        };
        result.write(stats);
        1
    }))
    .unwrap_or(-1)
}

/// Returns `1` if a loaded bufferbloat phase has sufficient ICMP and transfer evidence,
/// `0` otherwise, or `-1` on panic.
#[no_mangle]
pub extern "C" fn spanky_bufferbloat_has_evidence(
    idle_received: i32,
    loaded_received: i32,
    probes_during_traffic: i32,
    transfer_bytes: i64,
    minimum_bytes: i64,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        i32::from(has_bufferbloat_evidence(
            idle_received,
            loaded_received,
            probes_during_traffic,
            transfer_bytes,
            minimum_bytes,
        ))
    }))
    .unwrap_or(-1)
}

/// Evaluates a bufferbloat report's latency deltas, comparison validity, and severity grade.
///
/// Returns `1` on success or `-1` on null/unaligned pointer or panic.
///
/// # Safety
/// `input` must be aligned and readable. `result` must be aligned and writable.
#[no_mangle]
pub unsafe extern "C" fn spanky_bufferbloat_evaluate_report(
    input: *const BufferbloatReportInputFfi,
    result: *mut BufferbloatReportEvalFfi,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if input.is_null() || !input.is_aligned() || result.is_null() || !result.is_aligned() {
            return -1;
        }
        let eval = evaluate_bufferbloat_report(&*input);
        result.write(eval);
        1
    }))
    .unwrap_or(-1)
}
