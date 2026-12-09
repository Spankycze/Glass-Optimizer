//! Session policy exports: whether the RuntimeHost runs in a session and how
//! boolean verdicts are parsed.

use std::io;

use super::NativeCore;

impl NativeCore {
    pub fn should_run_in_session(
        &self,
        session_id: i32,
        watchdog: bool,
        watchdog_loop: bool,
        hardware_bridge: bool,
    ) -> bool {
        // SAFETY: Signatura odpovídá stabilnímu C ABI exportu.
        let result = unsafe {
            (self.should_run)(
                session_id,
                i32::from(watchdog),
                i32::from(watchdog_loop),
                i32::from(hardware_bridge),
            )
        };
        result != 0
    }
}

pub(super) fn verdict(value: i32) -> io::Result<bool> {
    match value {
        0 => Ok(false),
        1 => Ok(true),
        _ => Err(io::Error::new(
            io::ErrorKind::InvalidData,
            format!("NativeCore policy returned invalid verdict {value}"),
        )),
    }
}
