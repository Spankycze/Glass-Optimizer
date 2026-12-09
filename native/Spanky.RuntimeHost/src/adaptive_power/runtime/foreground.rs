use super::*;

pub(super) fn foreground_identity(native: &NativeCore) -> ForegroundIdentity {
    match native.read_foreground_identity() {
        Ok(identity) => {
            FOREGROUND_FAULT_REPORTED.store(false, Ordering::Relaxed);
            identity.unwrap_or_default()
        }
        Err(error) => {
            if FOREGROUND_FAULT_REPORTED
                .compare_exchange(false, true, Ordering::Relaxed, Ordering::Relaxed)
                .is_ok()
            {
                logging::error(
                    "power",
                    format!("AI_FOREGROUND_IDENTITY_UNREADABLE {error}"),
                    None,
                );
            }
            ForegroundIdentity::default()
        }
    }
}
