//! Owned workload stabilizer handle and its export bindings.

use std::io;

use crate::native::NativeCore;

use super::ffi::{StabilizerDestroy, StabilizerReset, StabilizerUpdateDistinct};

impl NativeCore {
    pub(crate) fn create_workload_stabilizer(&self) -> io::Result<WorkloadStabilizer> {
        // SAFETY: Export vytváří a vrací vlastněný native handle.
        let handle = unsafe { (self.power.stabilizer_create)() };
        if handle <= 0 {
            return Err(io::Error::other(
                "NativeCore nevytvořil workload stabilizer",
            ));
        }
        Ok(WorkloadStabilizer {
            handle,
            destroy: self.power.stabilizer_destroy,
            update_distinct: self.power.stabilizer_update_distinct,
            reset: self.power.stabilizer_reset,
        })
    }
}

pub struct WorkloadStabilizer {
    handle: isize,
    destroy: StabilizerDestroy,
    update_distinct: StabilizerUpdateDistinct,
    reset: StabilizerReset,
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
