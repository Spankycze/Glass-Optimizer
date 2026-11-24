use std::mem::size_of;
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::ptr::null_mut;

const ONE_MINUTE_TICKS: i64 = 600_000_000;

#[derive(Clone, Copy, Debug, Default, Eq, PartialEq)]
#[repr(i32)]
enum Workload {
    #[default]
    Unknown = 0,
    Idle = 1,
    Background = 2,
    Interactive = 3,
    Game = 4,
}

impl TryFrom<i32> for Workload {
    type Error = ();

    fn try_from(value: i32) -> Result<Self, Self::Error> {
        match value {
            0 => Ok(Self::Unknown),
            1 => Ok(Self::Idle),
            2 => Ok(Self::Background),
            3 => Ok(Self::Interactive),
            4 => Ok(Self::Game),
            _ => Err(()),
        }
    }
}

#[derive(Default)]
pub struct AiWorkloadStabilizer {
    stable: Workload,
    candidate: Workload,
    votes: i32,
    last_observed_cpu_sample_ticks: i64,
}

impl AiWorkloadStabilizer {
    fn update(&mut self, observed: Workload) -> Workload {
        if observed == Workload::Game {
            self.stable = Workload::Game;
            self.candidate = observed;
            self.votes = 0;
            return self.stable;
        }
        if self.stable == Workload::Game {
            return self.vote(observed, 2);
        }
        if self.stable == Workload::Unknown {
            self.stable = observed;
            self.candidate = observed;
            self.votes = 0;
            return self.stable;
        }
        if observed == self.stable {
            self.candidate = observed;
            self.votes = 0;
            return self.stable;
        }
        self.vote(observed, if observed == Workload::Idle { 3 } else { 2 })
    }

    fn update_distinct(&mut self, observed: Workload, cpu_sample_ticks: i64) -> Workload {
        if cpu_sample_ticks == 0 {
            return self.stable;
        }
        if self.last_observed_cpu_sample_ticks != 0
            && (self.last_observed_cpu_sample_ticks as i128 - cpu_sample_ticks as i128)
                >= ONE_MINUTE_TICKS as i128
        {
            *self = Self::default();
            self.last_observed_cpu_sample_ticks = cpu_sample_ticks;
            return self.stable;
        }
        if cpu_sample_ticks <= self.last_observed_cpu_sample_ticks {
            return self.stable;
        }
        self.last_observed_cpu_sample_ticks = cpu_sample_ticks;
        self.update(observed)
    }

    fn vote(&mut self, observed: Workload, required: i32) -> Workload {
        if self.candidate != observed {
            self.candidate = observed;
            self.votes = 1;
        } else {
            self.votes = self.votes.saturating_add(1);
        }
        if self.votes >= required {
            self.stable = observed;
            self.votes = 0;
        }
        self.stable
    }

    fn snapshot(&self) -> AiWorkloadStabilizerSnapshot {
        AiWorkloadStabilizerSnapshot {
            stable: self.stable as i32,
            candidate: self.candidate as i32,
            votes: self.votes,
            last_observed_cpu_sample_ticks: self.last_observed_cpu_sample_ticks,
        }
    }
}

#[repr(C)]
pub struct AiWorkloadStabilizerSnapshot {
    stable: i32,
    candidate: i32,
    votes: i32,
    last_observed_cpu_sample_ticks: i64,
}

const _: () = assert!(size_of::<AiWorkloadStabilizerSnapshot>() == 24);

#[no_mangle]
pub extern "C" fn spanky_ai_workload_stabilizer_create() -> *mut AiWorkloadStabilizer {
    catch_unwind(|| Box::into_raw(Box::new(AiWorkloadStabilizer::default()))).unwrap_or(null_mut())
}

/// # Safety
/// `handle` must be null or a live pointer returned by `spanky_ai_workload_stabilizer_create`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_workload_stabilizer_destroy(handle: *mut AiWorkloadStabilizer) {
    if handle.is_null() || !handle.is_aligned() {
        return;
    }
    // SAFETY: the caller guarantees that this is the live allocation from create.
    let _ = catch_unwind(AssertUnwindSafe(|| drop(Box::from_raw(handle))));
}

/// # Safety
/// `handle` must be live. `output` must point to one writable, aligned snapshot
/// that does not overlap the stabilizer allocation.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_workload_stabilizer_update(
    handle: *mut AiWorkloadStabilizer,
    observed: i32,
    output: *mut AiWorkloadStabilizerSnapshot,
) -> i32 {
    if handle.is_null() || !handle.is_aligned() || output.is_null() || !output.is_aligned() {
        return 0;
    }
    let result = catch_unwind(AssertUnwindSafe(|| -> Option<()> {
        let observed = Workload::try_from(observed).ok()?;
        // SAFETY: the caller guarantees a live stabilizer allocation.
        let state = &mut *handle;
        state.update(observed);
        // SAFETY: the caller guarantees one writable, aligned, non-overlapping snapshot.
        output.write(state.snapshot());
        Some(())
    }));
    i32::from(matches!(result, Ok(Some(()))))
}

/// # Safety
/// `handle` must be live. `output` must point to one writable, aligned snapshot
/// that does not overlap the stabilizer allocation.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_workload_stabilizer_update_distinct(
    handle: *mut AiWorkloadStabilizer,
    observed: i32,
    cpu_sample_ticks: i64,
    output: *mut AiWorkloadStabilizerSnapshot,
) -> i32 {
    if handle.is_null()
        || !handle.is_aligned()
        || output.is_null()
        || !output.is_aligned()
        || cpu_sample_ticks < 0
    {
        return 0;
    }
    let result = catch_unwind(AssertUnwindSafe(|| -> Option<()> {
        let observed = Workload::try_from(observed).ok()?;
        // SAFETY: the caller guarantees a live stabilizer allocation.
        let state = &mut *handle;
        state.update_distinct(observed, cpu_sample_ticks);
        // SAFETY: the caller guarantees one writable, aligned, non-overlapping snapshot.
        output.write(state.snapshot());
        Some(())
    }));
    i32::from(matches!(result, Ok(Some(()))))
}

/// # Safety
/// `handle` must be live.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_workload_stabilizer_reset(
    handle: *mut AiWorkloadStabilizer,
) -> i32 {
    if handle.is_null() || !handle.is_aligned() {
        return 0;
    }
    let result = catch_unwind(AssertUnwindSafe(|| {
        // SAFETY: the caller guarantees a live stabilizer allocation.
        *handle = AiWorkloadStabilizer::default();
    }));
    i32::from(result.is_ok())
}
