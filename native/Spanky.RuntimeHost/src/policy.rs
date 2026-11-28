use crate::native::NativeCore;

pub fn should_run_fallback(session_id: i32, hardware_bridge: bool) -> bool {
    hardware_bridge || session_id != 0
}

pub fn should_run_native(
    native: &NativeCore,
    session_id: i32,
    watchdog: bool,
    watchdog_loop: bool,
    hardware_bridge: bool,
) -> bool {
    native.should_run_in_session(session_id, watchdog, watchdog_loop, hardware_bridge)
}

pub fn run_probe(require_native: bool, native: Option<&NativeCore>) -> i32 {
    if require_native && native.is_none() {
        return 42;
    }
    if !should_run_fallback(1, false) {
        return 40;
    }
    if should_run_fallback(0, false) {
        return 43;
    }
    if !should_run_fallback(0, true) {
        return 44;
    }
    if require_native {
        let Some(native) = native else {
            return 42;
        };
        if !should_run_native(native, 1, false, false, false) {
            return 45;
        }
        if should_run_native(native, 0, false, false, false) {
            return 46;
        }
        if !should_run_native(native, 0, false, false, true) {
            return 47;
        }
        for session in 0..=1 {
            for watchdog in [false, true] {
                for watchdog_loop in [false, true] {
                    for bridge in [false, true] {
                        let native_result =
                            should_run_native(native, session, watchdog, watchdog_loop, bridge);
                        if native_result != should_run_fallback(session, bridge) {
                            return 49;
                        }
                    }
                }
            }
        }
    }
    if env!("CARGO_PKG_NAME").is_empty() {
        41
    } else {
        0
    }
}

pub fn run_policy_benchmark(use_native: bool, native: Option<&NativeCore>, iterations: i32) -> i32 {
    if use_native && native.is_none() {
        return 42;
    }
    let mut checksum = 0_i64;
    for i in 0..iterations {
        let session = i & 1;
        let bridge = (i & 2) != 0;
        let run = if use_native {
            let Some(native) = native else {
                return 42;
            };
            should_run_native(native, session, false, false, bridge)
        } else {
            should_run_fallback(session, bridge)
        };
        if run {
            checksum += 1;
        }
    }
    if checksum == i64::from(iterations) * 3 / 4 {
        0
    } else {
        48
    }
}
