//! Negative cache for native Win32 ERROR_ACCESS_DENIED CPU reads, owned by
//! NativeCore.
//!
//! The cache never suppresses the current foreground process. A denial is
//! retried after four CPU snapshots or eight seconds, whichever comes first,
//! and the whole cache is dropped when the wall clock rolls backwards. There
//! are no name exemptions: the suppressed read has already failed, and the
//! native process name stays available to every caller.

use crate::ai_candidates::ordinal_equal;
use crate::net_semantics::is_cs_whitespace;
use std::collections::hash_map::Entry;
use std::collections::HashMap;

const MAX_NAME: usize = 32_768;
const RECHECK_EVERY_CYCLES: i32 = 4;
const MAXIMUM_ENTRIES: usize = 256;
const MINIMUM_DENIED_ENTRIES_FOR_SKIPPING: usize = 8;
const RETRY_TICKS: i64 = 80_000_000;

fn is_blank(name: &[u16]) -> bool {
    name.is_empty()
        || name
            .iter()
            .all(|&unit| char::from_u32(unit as u32).is_some_and(is_cs_whitespace))
}

unsafe fn cache_text<'a>(name: *const u16, length: u32) -> Option<&'a [u16]> {
    if length == 0 {
        Some(&[])
    } else if length as usize > MAX_NAME || name.is_null() || !name.is_aligned() {
        None
    } else {
        Some(std::slice::from_raw_parts(name, length as usize))
    }
}

struct DeniedEntry {
    name: Vec<u16>,
    retry_cycle: i32,
    denied_ticks: i64,
    sequence: u64,
}

pub struct CpuDeniedCache {
    denied: HashMap<i32, DeniedEntry>,
    sequence: u64,
    cycle: i32,
    cycle_ticks: i64,
    has_cycle_ticks: bool,
    suppressed: i32,
    access_denied: i32,
}

impl CpuDeniedCache {
    fn new() -> Self {
        Self {
            // Pre-sizing mirrors the managed cache so a full scan never grows
            // the map while denied PIDs are being recorded.
            denied: HashMap::with_capacity(MAXIMUM_ENTRIES),
            sequence: 0,
            cycle: 0,
            cycle_ticks: 0,
            has_cycle_ticks: false,
            suppressed: 0,
            access_denied: 0,
        }
    }

    fn expired(&self, entry: &DeniedEntry) -> bool {
        self.cycle >= entry.retry_cycle
            || self.cycle_ticks < entry.denied_ticks
            || self.cycle_ticks - entry.denied_ticks >= RETRY_TICKS
    }

    fn prune_expired(&mut self) {
        if self.denied.is_empty() {
            return;
        }
        let expired: Vec<i32> = self
            .denied
            .iter()
            .filter(|(_, entry)| self.expired(entry))
            .map(|(pid, _)| *pid)
            .collect();
        for pid in expired {
            self.denied.remove(&pid);
        }
    }

    fn reclaim_capacity(&mut self, pid: i32) {
        if self.denied.len() < MAXIMUM_ENTRIES || self.denied.contains_key(&pid) {
            return;
        }
        // A stale denial must never displace a live entry, so prune first.
        self.prune_expired();
        if self.denied.len() < MAXIMUM_ENTRIES || self.denied.contains_key(&pid) {
            return;
        }
        // Evict only the oldest denial; clearing the whole cache caused a
        // burst of redundant native access-denied calls on the next tick.
        let oldest = self
            .denied
            .iter()
            .min_by_key(|(_, entry)| (entry.retry_cycle, entry.sequence))
            .map(|(pid, _)| *pid);
        if let Some(oldest) = oldest {
            self.denied.remove(&oldest);
        }
    }

    fn begin_cycle(&mut self, now_ticks: i64) {
        let clock_rolled_back = self.has_cycle_ticks && now_ticks < self.cycle_ticks;
        self.cycle_ticks = now_ticks;
        self.has_cycle_ticks = true;
        self.cycle = self.cycle.wrapping_add(1);
        self.suppressed = 0;
        self.access_denied = 0;
        if clock_rolled_back {
            // Invalid timestamps must never contribute to the >=8 PID gate.
            self.denied.clear();
            return;
        }
        if self.cycle & 7 != 0 || self.denied.is_empty() {
            return;
        }
        self.prune_expired();
    }

    fn probe_skip(&self, pid: i32, foreground_pid: i32) -> i32 {
        // Cheap PID-only step: a process that was never denied is resolved
        // without marshalling its name at all.
        if pid <= 0
            || pid == foreground_pid
            || self.denied.len() < MINIMUM_DENIED_ENTRIES_FOR_SKIPPING
        {
            return 0;
        }
        i32::from(self.denied.contains_key(&pid))
    }

    fn confirm_skip(&mut self, pid: i32, name: &[u16]) -> i32 {
        if is_blank(name) {
            return 0;
        }
        let entry = match self.denied.get(&pid) {
            Some(entry) => entry,
            None => return 0,
        };
        if !ordinal_equal(&entry.name, name) || self.expired(entry) {
            // New name or retry point: try fresh CPU time.
            self.denied.remove(&pid);
            return 0;
        }
        self.suppressed = self.suppressed.wrapping_add(1);
        1
    }

    fn record_denied(&mut self, pid: i32, name: &[u16], foreground_pid: i32) -> Result<(), ()> {
        self.access_denied = self.access_denied.wrapping_add(1);
        if pid <= 0 || pid == foreground_pid || is_blank(name) {
            return Ok(());
        }
        let mut stored = Vec::new();
        stored.try_reserve_exact(name.len()).map_err(|_| ())?;
        stored.extend_from_slice(name);
        self.reclaim_capacity(pid);
        let retry_cycle = self.cycle.wrapping_add(RECHECK_EVERY_CYCLES);
        match self.denied.entry(pid) {
            // Re-recording keeps the insertion position; only the retry point
            // and the denial instant move forward.
            Entry::Occupied(mut existing) => {
                let entry = existing.get_mut();
                entry.name = stored;
                entry.retry_cycle = retry_cycle;
                entry.denied_ticks = self.cycle_ticks;
            }
            Entry::Vacant(vacant) => {
                let sequence = self.sequence;
                self.sequence = self.sequence.wrapping_add(1);
                vacant.insert(DeniedEntry {
                    name: stored,
                    retry_cycle,
                    denied_ticks: self.cycle_ticks,
                    sequence,
                });
            }
        }
        Ok(())
    }
}

// The handle owns all state and names. Calls must be serialized by its owner;
// no managed pointer is retained and only destroy releases the Box.
#[no_mangle]
pub extern "C" fn spanky_ai_cpu_denied_create() -> *mut CpuDeniedCache {
    Box::into_raw(Box::new(CpuDeniedCache::new()))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_cpu_denied_destroy(handle: *mut CpuDeniedCache) {
    if !handle.is_null() && handle.is_aligned() {
        drop(Box::from_raw(handle));
    }
}

unsafe fn cache<'a>(handle: *mut CpuDeniedCache) -> Option<&'a mut CpuDeniedCache> {
    if handle.is_null() || !handle.is_aligned() {
        None
    } else {
        Some(&mut *handle)
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_cpu_denied_begin_cycle(
    handle: *mut CpuDeniedCache,
    now_ticks: i64,
) -> i32 {
    match cache(handle) {
        Some(state) => {
            state.begin_cycle(now_ticks);
            1
        }
        None => 0,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_cpu_denied_probe_skip(
    handle: *mut CpuDeniedCache,
    pid: i32,
    foreground_pid: i32,
) -> i32 {
    match cache(handle) {
        Some(state) => state.probe_skip(pid, foreground_pid),
        None => -1,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_cpu_denied_confirm_skip(
    handle: *mut CpuDeniedCache,
    pid: i32,
    name: *const u16,
    name_len: u32,
) -> i32 {
    let Some(name) = cache_text(name, name_len) else {
        return -1;
    };
    match cache(handle) {
        Some(state) => state.confirm_skip(pid, name),
        None => -1,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_cpu_denied_record(
    handle: *mut CpuDeniedCache,
    pid: i32,
    name: *const u16,
    name_len: u32,
    foreground_pid: i32,
) -> i32 {
    let Some(name) = cache_text(name, name_len) else {
        return -1;
    };
    match cache(handle) {
        Some(state) => i32::from(state.record_denied(pid, name, foreground_pid).is_ok()),
        None => -1,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_cpu_denied_counters(
    handle: *mut CpuDeniedCache,
    suppressed: *mut i32,
    access_denied: *mut i32,
    entries: *mut i32,
) -> i32 {
    if suppressed.is_null()
        || access_denied.is_null()
        || entries.is_null()
        || !suppressed.is_aligned()
        || !entries.is_aligned()
    {
        return 0;
    }
    match cache(handle) {
        Some(state) => {
            *suppressed = state.suppressed;
            *access_denied = state.access_denied;
            *entries = state.denied.len() as i32;
            1
        }
        None => 0,
    }
}
