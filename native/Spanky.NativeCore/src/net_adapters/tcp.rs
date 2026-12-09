//! Global TCP state: RSS, receive-window auto-tuning and ECN.

use crate::cim_read;

/// Reads global RSS, receive-window auto-tuning and ECN state.
/// Returns `-1` unless all three values are available and recognized.
///
/// # Safety
/// All out pointers must be writable for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_tcp_global_state(
    rss: *mut i32,
    auto_tuning: *mut i32,
    ecn: *mut i32,
) -> i32 {
    if rss.is_null()
        || auto_tuning.is_null()
        || ecn.is_null()
        || !rss.is_aligned()
        || !auto_tuning.is_aligned()
        || !ecn.is_aligned()
    {
        return -1;
    }
    // SAFETY: the caller guarantees writable, aligned storage for all outputs.
    unsafe {
        rss.write(-1);
        auto_tuning.write(-1);
        ecn.write(-1);
    }
    let Ok(Some((rss_state, auto_tuning_state, ecn_state))) =
        std::panic::catch_unwind(cim_read::tcp_global_state)
    else {
        return -1;
    };
    // SAFETY: the pointers were checked above and remain valid for this call.
    unsafe {
        rss.write(rss_state);
        auto_tuning.write(auto_tuning_state);
        ecn.write(ecn_state);
    }
    0
}
