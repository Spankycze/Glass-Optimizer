use std::sync::atomic::{AtomicBool, Ordering};

use crate::adaptive_power_types::ForegroundIdentity;
use crate::logging;
use crate::native::NativeCore;

/// Odmítnuté čtení přední oblasti se dosud chovalo jako „žádné aktivní okno".
/// Shoda pak vyšla neshodná, `tick` vrátil `Ok(())` ještě než napsal status, a
/// AI motor se celý vypnul bez jediné značky – zatímco „skutečně žádné okno"
/// je zdravý stav. Značka se tiskne jen na hraně přechodu, aby odpojená
/// relace nezaplavila kanál každý druhý tick.
static FOREGROUND_FAULT_REPORTED: AtomicBool = AtomicBool::new(false);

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
