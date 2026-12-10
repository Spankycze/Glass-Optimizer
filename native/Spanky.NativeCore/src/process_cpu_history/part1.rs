use super::*;

impl ProcessCpuHistory {
    pub(super) fn new() -> Self {
        Self {
            previous: CpuTimeMap::default(),
            next: CpuTimeMap::default(),
            prepared: Vec::new(),
            preparation_id: 0,
            preparing: false,
            prepared_valid: false,
        }
    }

    pub(crate) fn begin_prepare(&mut self) {
        self.next.values.clear();
        self.next.names.clear();
        self.prepared.clear();
        self.preparing = true;
        self.prepared_valid = false;
    }

    pub(crate) fn stage_unreadable(&mut self) {
        if self.preparing {
            self.prepared.push(None);
        }
    }

    pub(super) fn stage_into(
        next: &mut CpuTimeMap,
        prepared: &mut Vec<Option<PreparedCpuTime>>,
        pid: u32,
        name: &str,
        cpu_ticks: u64,
        creation_time: Option<u64>,
    ) {
        let Some(pid) = i32::try_from(pid).ok() else {
            prepared.push(None);
            return;
        };
        let Ok(name_len) = u32::try_from(name.len()) else {
            prepared.push(None);
            return;
        };
        let Ok(name_start) = u32::try_from(next.names.len()) else {
            prepared.push(None);
            return;
        };
        next.names.push_str(name);
        prepared.push(Some(PreparedCpuTime {
            pid,
            sample: StoredCpuTime {
                ticks: cpu_ticks.min(CPU_TICKS_MAX as u64) as i64,
                creation_time,
                name_start,
                name_len,
            },
        }));
    }

    pub(crate) fn stage(
        &mut self,
        pid: u32,
        name: &str,
        cpu_ticks: u64,
        creation_time: Option<u64>,
    ) {
        if self.preparing {
            Self::stage_into(
                &mut self.next,
                &mut self.prepared,
                pid,
                name,
                cpu_ticks,
                creation_time,
            );
        }
    }

    pub(crate) fn stage_adaptive_source(
        &mut self,
        pid: u32,
        current_name: &str,
        source: AdaptiveNameSource,
        cpu_ticks: u64,
        creation_time: Option<u64>,
    ) {
        if !self.preparing {
            return;
        }
        let name = match source {
            AdaptiveNameSource::Current => current_name,
            AdaptiveNameSource::Previous(sample) => {
                let Some(name) = Self::stored_name(&self.previous.names, sample) else {
                    self.prepared.push(None);
                    return;
                };
                name
            }
        };
        Self::stage_into(
            &mut self.next,
            &mut self.prepared,
            pid,
            name,
            cpu_ticks,
            creation_time,
        );
    }

    pub(crate) fn finish_prepare(&mut self) -> bool {
        self.preparing = false;
        let Some(next_id) = self.preparation_id.checked_add(1) else {
            self.prepared_valid = false;
            return false;
        };
        self.preparation_id = next_id;
        self.prepared_valid = true;
        true
    }

    pub(super) fn prepared_id(&self) -> Option<u64> {
        self.prepared_valid.then_some(self.preparation_id)
    }

    pub(super) fn previous_sample(&self, pid: u32, creation_time: Option<u64>) -> Option<StoredCpuTime> {
        let pid = i32::try_from(pid).ok()?;
        let sample = self.previous.values.get(&pid).copied()?;
        match (sample.creation_time, creation_time) {
            (Some(previous), Some(current)) if previous == current => Some(sample),
            _ => None,
        }
    }

    pub(super) fn stored_name(names: &str, sample: StoredCpuTime) -> Option<&str> {
        let start = sample.name_start as usize;
        let end = start.checked_add(sample.name_len as usize)?;
        names.get(start..end)
    }

    pub(super) fn previous_name(&self, sample: StoredCpuTime) -> Option<&str> {
        Self::stored_name(&self.previous.names, sample)
    }

    pub(crate) fn previous_cpu_ticks(
        &self,
        pid: u32,
        name: &str,
        creation_time: Option<u64>,
    ) -> Option<i64> {
        let sample = self.previous_sample(pid, creation_time)?;
        let stored_name = self.previous_name(sample)?;
        ordinal_eq(stored_name, name).then_some(sample.ticks)
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "adaptive snapshot policy and process identity stay explicit at the FFI boundary"
    )]
    pub(crate) fn adaptive_source(
        &self,
        pid: u32,
        comparable_window: bool,
        refresh_names: bool,
        foreground_pid: u32,
        cpu_known: bool,
        cpu_ticks: u64,
        creation_time: Option<u64>,
    ) -> (AdaptiveNameSource, i64) {
        let previous = if comparable_window {
            self.previous_sample(pid, creation_time)
        } else {
            None
        };
        let previous_ticks = previous.map_or(-1, |sample| sample.ticks);
        let reused = cpu_known
            && !refresh_names
            && pid != foreground_pid
            && previous.is_some_and(|sample| {
                cpu_ticks >= sample.ticks as u64
                    && self
                        .previous_name(sample)
                        .is_some_and(|name| !name.is_empty())
            });
        let source = if reused {
            previous.map_or(AdaptiveNameSource::Current, AdaptiveNameSource::Previous)
        } else {
            AdaptiveNameSource::Current
        };
        (source, previous_ticks)
    }

    pub(crate) fn adaptive_name<'a>(
        &'a self,
        source: AdaptiveNameSource,
        current_name: &'a str,
    ) -> &'a str {
        match source {
            AdaptiveNameSource::Current => current_name,
            AdaptiveNameSource::Previous(sample) => {
                self.previous_name(sample).unwrap_or(current_name)
            }
        }
    }

    pub(crate) fn reset(&mut self) {
        self.previous.values.clear();
        self.previous.names.clear();
        self.next.values.clear();
        self.next.names.clear();
        self.prepared.clear();
        self.preparing = false;
        self.prepared_valid = false;
    }

    pub(super) fn commit(&mut self, preparation_id: u64, retained: &[u8], row_count: usize) -> bool {
        if !self.prepared_valid
            || preparation_id != self.preparation_id
            || row_count != self.prepared.len()
            || retained.len() != row_count.div_ceil(8)
        {
            return false;
        }
        let prepared = std::mem::take(&mut self.prepared);
        for (index, sample) in prepared.into_iter().enumerate() {
            if retained[index / 8] & (1u8 << (index % 8)) == 0 {
                continue;
            }
            if let Some(sample) = sample {
                self.next.values.insert(sample.pid, sample.sample);
            }
        }
        std::mem::swap(&mut self.previous, &mut self.next);
        self.prepared_valid = false;
        true
    }
}

impl Drop for ProcessCpuHistoryHandle {
    fn drop(&mut self) {
        if !self.0.is_null() {
            // SAFETY: This handle exclusively owns the state pointer until it is dropped.
            unsafe { drop(Box::from_raw(self.0)) };
        }
    }
}

/// # Safety
/// `handle` must be null or come from `spanky_process_cpu_history_create` and be destroyed once.
#[no_mangle]
pub unsafe extern "C" fn spanky_process_cpu_history_destroy(handle: *mut ProcessCpuHistoryHandle) {
    let result = catch_unwind(AssertUnwindSafe(|| {
        if handle.is_null() {
            return;
        }
        // SAFETY: The FFI contract transfers ownership of this exact handle to destroy.
        drop(unsafe { Box::from_raw(handle) });
    }));
    let _ = result;
}

#[no_mangle]
pub extern "C" fn spanky_process_cpu_history_create() -> *mut ProcessCpuHistoryHandle {
    catch_unwind(|| {
        let state = Box::into_raw(Box::new(ProcessCpuHistory::new()));
        Box::into_raw(Box::new(ProcessCpuHistoryHandle(state)))
    })
    .unwrap_or(std::ptr::null_mut())
}
