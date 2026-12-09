//! WMI event subscription: the registration, stop and last-status exports.

use crate::{read_bounded_utf16, wmi_events};

/// Subscribes to a CIM event `query` in `namespace` and calls `callback` for
/// every indication. `0` means the registration call was accepted and the sink
/// is live. `-1` means COM could not be initialized on this thread, `-2` the
/// namespace could not be reached, `-3` that WMI rejected the subscription call
/// (see `spanky_wmi_events_last_status` for the raw code) and `-4` that another
/// subscription is already running. Every non-zero value leaves nothing running,
/// so the caller must use its own watcher.
///
/// # Safety
/// `namespace` and `query` must be null or UTF-16 strings of at most 512 and
/// 2048 units. `callback`, when present, must remain callable until
/// `spanky_wmi_events_stop` returns, and it must not let an exception escape
/// back into the native call stack.
#[no_mangle]
pub unsafe extern "C" fn spanky_wmi_events_start(
    namespace: *const u16,
    query: *const u16,
    callback: Option<wmi_events::Indication>,
) -> i32 {
    let (Some(namespace), Some(query)) = (
        read_bounded_utf16(namespace, 512),
        read_bounded_utf16(query, 2048),
    ) else {
        return wmi_events::REFUSED_COM;
    };
    wmi_events::start(&namespace, &query, callback)
}

/// Stops the subscription. Stopping is idempotent, so this always answers `0`.
#[no_mangle]
pub extern "C" fn spanky_wmi_events_stop() -> i32 {
    wmi_events::stop();
    wmi_events::STARTED
}

/// Raw completion status of the last subscription attempt, so the caller can
/// write the `WBEM_*` code that explains a refusal into its own log.
#[no_mangle]
pub extern "C" fn spanky_wmi_events_last_status() -> i32 {
    wmi_events::last_status()
}
