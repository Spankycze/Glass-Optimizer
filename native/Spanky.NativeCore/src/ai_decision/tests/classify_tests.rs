use super::super::workload::spanky_ai_classify_workload;
use super::super::*;
use super::units;

fn classify(foreground: Option<&str>, top: Option<&str>, top_percent: f64, load: f64) -> i32 {
    let foreground = foreground.map(units);
    let top = top.map(units);
    // SAFETY: null stands for "no process"; the buffers outlive the call.
    unsafe {
        spanky_ai_classify_workload(
            0,
            0,
            foreground.as_ref().map_or(std::ptr::null(), |u| u.as_ptr()),
            top.as_ref().map_or(std::ptr::null(), |u| u.as_ptr()),
            top_percent,
            load,
        )
    }
}

#[test]
fn a_game_or_an_idle_desktop_short_circuits_the_classification() {
    // SAFETY: no process pointers are read on these paths.
    unsafe {
        assert_eq!(
            spanky_ai_classify_workload(1, 0, std::ptr::null(), std::ptr::null(), 0.0, 0.0),
            WL_GAME
        );
        assert_eq!(
            spanky_ai_classify_workload(0, 1, std::ptr::null(), std::ptr::null(), 0.0, 0.0),
            WL_IDLE
        );
    }
}

#[test]
fn unusable_telemetry_or_a_missing_foreground_is_unknown() {
    assert_eq!(classify(None, None, f64::NAN, 10.0), WL_UNKNOWN);
    assert_eq!(classify(None, None, 10.0, 200.0), WL_UNKNOWN);
    assert_eq!(classify(None, None, 10.0, 10.0), WL_UNKNOWN);
    // Blank names normalise to no process at all.
    assert_eq!(classify(Some("   "), None, 10.0, 10.0), WL_UNKNOWN);
}

#[test]
fn an_unreadable_process_name_is_an_argument_error() {
    // A lone high surrogate is not a name, so the pointer is refused.
    let broken: [u16; 3] = [0xd800, 0x41, 0];
    // SAFETY: the buffer is NUL terminated; only its contents are invalid.
    let status =
        unsafe { spanky_ai_classify_workload(0, 0, broken.as_ptr(), std::ptr::null(), 10.0, 10.0) };
    assert_eq!(status, -1);
}

#[test]
fn the_foreground_wins_unless_the_background_clearly_dominates() {
    assert_eq!(
        classify(Some("App"), Some("App"), 10.0, 10.0),
        WL_INTERACTIVE
    );
    // A different worker at half the total load dominates the foreground.
    assert_eq!(
        classify(Some("App"), Some("Worker"), 50.0, 90.0),
        WL_BACKGROUND
    );
    // The same worker at a rounding-error load does not.
    assert_eq!(
        classify(Some("App"), Some("Worker"), 1.0, 90.0),
        WL_INTERACTIVE
    );
    // Below the absolute floor the background never dominates.
    assert_eq!(
        classify(Some("App"), Some("Worker"), 2.0, 1.0),
        WL_INTERACTIVE
    );
}
