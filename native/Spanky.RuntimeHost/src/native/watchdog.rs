//! Fan watchdog exports: restart, periodic work and heartbeat decisions.

use std::io;

use super::{verdict, NativeCore};

impl NativeCore {
    pub fn watchdog_should_restart(&self, heartbeat_fresh: bool) -> io::Result<bool> {
        // SAFETY: Export přebírá jedinou bool hodnotu.
        verdict(unsafe { (self.watchdog_should_restart)(u8::from(heartbeat_fresh)) })
    }

    pub fn watchdog_periodic_due(
        &self,
        last_utc: i64,
        now_utc: i64,
        interval_ticks: i64,
    ) -> io::Result<bool> {
        // SAFETY: Export přebírá tři hodnoty .NET ticků.
        verdict(unsafe { (self.watchdog_periodic_due)(last_utc, now_utc, interval_ticks) })
    }

    pub fn watchdog_matches_process_start(
        &self,
        started_utc: i64,
        heartbeat_utc: i64,
    ) -> io::Result<bool> {
        // SAFETY: Export přebírá dvě hodnoty .NET ticků.
        verdict(unsafe { (self.watchdog_matches_start)(started_utc, heartbeat_utc) })
    }

    pub fn watchdog_heartbeat_fresh(
        &self,
        written_utc: i64,
        now_utc: i64,
        max_age_ticks: i64,
    ) -> io::Result<bool> {
        // SAFETY: Export přebírá tři hodnoty .NET ticků.
        verdict(unsafe { (self.watchdog_heartbeat_fresh)(written_utc, now_utc, max_age_ticks) })
    }
}
