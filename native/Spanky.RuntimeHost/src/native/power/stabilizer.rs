//! Owned native workload-stabilizer handle.

use std::io;

use super::ffi::{StabilizerDestroy, StabilizerReset, StabilizerUpdateDistinct};

pub struct WorkloadStabilizer {
    pub(crate) handle: isize,
    pub(crate) destroy: StabilizerDestroy,
    pub(crate) update_distinct: StabilizerUpdateDistinct,
    pub(crate) reset: StabilizerReset,
}

impl WorkloadStabilizer {
    pub(crate) fn update_distinct(
        &mut self,
        observed: i32,
        sample_ticks: i64,
    ) -> io::Result<crate::adaptive_power_types::WorkloadStabilizerSnapshot> {
        let mut snapshot = crate::adaptive_power_types::WorkloadStabilizerSnapshot {
            stable: 0,
            candidate: 0,
            votes: 0,
            last_observed_cpu_sample_ticks: 0,
        };
        // SAFETY: Handle vlastní tato instance a snapshot žije po celé volání.
        let result =
            unsafe { (self.update_distinct)(self.handle, observed, sample_ticks, &mut snapshot) };
        if result != 1 {
            return Err(io::Error::other(
                "Workload stabilizer odmítl distinct update",
            ));
        }
        Ok(snapshot)
    }

    pub(crate) fn reset(&mut self) -> io::Result<()> {
        // SAFETY: Handle vlastní tato instance.
        if unsafe { (self.reset)(self.handle) } == 1 {
            Ok(())
        } else {
            Err(io::Error::other("Workload stabilizer odmítl reset"))
        }
    }
}

impl Drop for WorkloadStabilizer {
    fn drop(&mut self) {
        // SAFETY: Handle vlastní tato instance a je uvolněn právě jednou.
        unsafe { (self.destroy)(self.handle) };
    }
}
