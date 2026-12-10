use super::*;

impl ProcessHistory {
    pub(crate) fn new(functions: Functions) -> io::Result<Self> {
        // SAFETY: Export vytváří vlastněný native handle bez argumentů.
        let handle = unsafe { (functions.history_create)() };
        if handle <= 0 {
            return Err(io::Error::other(
                "NativeCore nevytvořil process CPU historii",
            ));
        }
        Ok(Self { handle, functions })
    }

    pub(crate) fn snapshot(&mut self) -> io::Result<(Vec<RawProcessRow>, u64)> {
        let mut preparation_id = 0_u64;
        let handle = self.handle;
        let snapshot = self.functions.history_snapshot;
        let text = read_utf8_snapshot(|buffer, capacity| {
            // SAFETY: handle vlastní tato instance; buffer a preparation ID žijí po celé volání.
            unsafe { snapshot(handle, buffer, capacity, &mut preparation_id) }
        })?;
        if preparation_id == 0 {
            return Err(io::Error::other("Process CPU snapshot nemá preparation ID"));
        }
        Ok((parse_process_snapshot(&text)?, preparation_id))
    }

    pub(crate) fn commit(
        &mut self,
        preparation_id: u64,
        retained: &[u8],
        row_count: usize,
    ) -> io::Result<()> {
        if preparation_id == 0
            || retained.len() != row_count.div_ceil(8)
            || row_count > u32::MAX as usize
        {
            return Err(invalid_data("Neplatný process CPU commit"));
        }
        // SAFETY: handle vlastní tato instance; retained je platný buffer přesné délky.
        let result = unsafe {
            (self.functions.history_commit)(
                self.handle,
                preparation_id,
                retained.as_ptr(),
                retained.len() as u32,
                row_count as u32,
            )
        };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::other("NativeCore odmítl process CPU commit"))
        }
    }
}

impl Drop for ProcessHistory {
    fn drop(&mut self) {
        // SAFETY: Handle vlastní tato instance a je uvolněn právě jednou.
        unsafe { (self.functions.history_destroy)(self.handle) };
    }
}

impl Accumulator {
    pub(crate) fn new(functions: Functions) -> io::Result<Self> {
        // SAFETY: Export vytváří vlastněný native handle bez argumentů.
        let handle = unsafe { (functions.accumulator_create)() };
        if handle.is_null() {
            return Err(io::Error::other(
                "NativeCore nevytvořil process accumulator",
            ));
        }
        Ok(Self {
            handle: handle as isize,
            functions,
        })
    }

    pub(crate) fn pointer(&self) -> *mut c_void {
        self.handle as *mut c_void
    }

    pub(crate) fn reset(&mut self) -> io::Result<()> {
        // SAFETY: Handle vlastní tato instance.
        let result = unsafe { (self.functions.accumulator_reset)(self.pointer()) };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::other("NativeCore odmítl reset accumulatoru"))
        }
    }

    pub(crate) fn add(&mut self, pid: i32, name: &str, cpu: f64, observed: bool) -> io::Result<()> {
        let name = utf16(name);
        // SAFETY: Handle vlastní tato instance a name žije po celé dobu volání.
        let result = unsafe {
            (self.functions.accumulator_add)(
                self.pointer(),
                pid,
                name.as_ptr(),
                name.len() as u32,
                cpu,
                u8::from(observed),
            )
        };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::other(
                "NativeCore odmítl process accumulator záznam",
            ))
        }
    }

    pub(crate) fn total(&mut self) -> io::Result<f64> {
        let mut total = f64::NAN;
        // SAFETY: Handle vlastní tato instance a total ukazuje na platnou lokální f64.
        let result = unsafe { (self.functions.accumulator_total)(self.pointer(), &mut total) };
        if result == 1 {
            Ok(total)
        } else {
            Err(io::Error::other("NativeCore nevrátil accumulator total"))
        }
    }
}

impl Drop for Accumulator {
    fn drop(&mut self) {
        // SAFETY: Handle vlastní tato instance a je uvolněn právě jednou.
        unsafe { (self.functions.accumulator_destroy)(self.pointer()) };
    }
}

impl DeniedCpuCache {
    pub(crate) fn new(functions: Functions) -> io::Result<Self> {
        // SAFETY: Export vytváří vlastněný native handle bez argumentů.
        let handle = unsafe { (functions.denied_create)() };
        if handle.is_null() {
            return Err(io::Error::other("NativeCore nevytvořil denied CPU cache"));
        }
        Ok(Self {
            handle: handle as isize,
            functions,
        })
    }

    pub(crate) fn pointer(&self) -> *mut c_void {
        self.handle as *mut c_void
    }

    pub(crate) fn begin_cycle(&mut self, now_ticks: i64) -> io::Result<()> {
        // SAFETY: Handle vlastní tato instance.
        let result = unsafe { (self.functions.denied_begin)(self.pointer(), now_ticks) };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::other("NativeCore odmítl denied CPU cycle"))
        }
    }

    pub(crate) fn should_skip(
        &mut self,
        pid: i32,
        name: &str,
        foreground_pid: i32,
    ) -> io::Result<bool> {
        // SAFETY: Handle vlastní tato instance.
        let state = unsafe { (self.functions.denied_probe)(self.pointer(), pid, foreground_pid) };
        match state {
            0 => Ok(false),
            1 => {
                let name = utf16(name);
                // SAFETY: Handle vlastní tato instance a name žije po celé dobu volání.
                let result = unsafe {
                    (self.functions.denied_confirm)(
                        self.pointer(),
                        pid,
                        name.as_ptr(),
                        name.len() as u32,
                    )
                };
                match result {
                    0 => Ok(false),
                    1 => Ok(true),
                    _ => Err(io::Error::other("Neplatný denied CPU name verdict")),
                }
            }
            _ => Err(io::Error::other("Neplatný denied CPU probe verdict")),
        }
    }
}

impl Drop for DeniedCpuCache {
    fn drop(&mut self) {
        // SAFETY: Handle vlastní tato instance a je uvolněn právě jednou.
        unsafe { (self.functions.denied_destroy)(self.pointer()) };
    }
}

impl Sample {
    pub(crate) fn invalid(ticks: i64, cpu: f64, memory: f64, reason: impl Into<String>) -> Self {
        Self {
            ticks,
            cpu,
            memory,
            delay: f64::NAN,
            fixed_work: f64::NAN,
            foreground: f64::NAN,
            temperature: None,
            workload: String::new(),
            valid: false,
            reason: reason.into(),
        }
    }
}

impl FfiSample {
    pub(crate) fn new(sample: &Sample) -> Self {
        let workload = utf16(&sample.workload);
        let value = PerformanceSample {
            ticks: sample.ticks,
            cpu: sample.cpu,
            memory: sample.memory,
            delay: sample.delay,
            fixed_work: sample.fixed_work,
            foreground: sample.foreground,
            temperature: sample.temperature.unwrap_or(0.0),
            workload: workload.as_ptr(),
            workload_len: workload.len() as u32,
            valid: u8::from(sample.valid),
            temperature_present: u8::from(sample.temperature.is_some()),
        };
        Self {
            value,
            _workload: workload,
        }
    }
}

pub(crate) fn ffi_window(samples: &[Sample]) -> Vec<FfiSample> {
    samples.iter().map(FfiSample::new).collect()
}

pub(crate) fn ffi_values(samples: &[FfiSample]) -> Vec<PerformanceSample> {
    samples.iter().map(|sample| sample.value).collect()
}

impl Probe {

    pub(crate) fn new(functions: Functions, processors: i32) -> io::Result<Self> {
        Ok(Self {
            history: ProcessHistory::new(functions)?,
            accumulator: Accumulator::new(functions)?,
            denied: DeniedCpuCache::new(functions)?,
            functions,
            processors,
            previous_idle: 0,
            previous_total: 0,
            previous_ticks: 0,
            previous_cpu_readable: false,
            fixed_work_warmed: false,
        })
    }

    pub(crate) fn sample(&mut self, cancellation: &CancellationToken) -> SampleOutcome {
        if cancellation.is_cancelled() {
            return SampleOutcome::Cancelled;
        }
        match self.sample_core(cancellation) {
            Ok(sample) => SampleOutcome::Sample(sample),
            Err(error)
                if error.kind() == io::ErrorKind::Interrupted || cancellation.is_cancelled() =>
            {
                SampleOutcome::Cancelled
            }
            Err(_) => SampleOutcome::Failed,
        }
    }
}
