use std::ffi::c_void;
use std::io;

use windows::Win32::System::Threading::{GetActiveProcessorCount, ALL_PROCESSOR_GROUPS};

use crate::adaptive_power_types::{parse_process_snapshot, RawProcessRow};

use super::functions::Functions;
use super::{invalid_data, utf16, MAX_SNAPSHOT_BYTES};

#[derive(Clone, Debug)]
pub(super) struct SystemIdentity {
    cpu_name: String,
    pub(super) windows_build: i32,
}

impl SystemIdentity {
    pub(super) fn read(functions: &Functions) -> io::Result<Self> {
        // SAFETY: Null output s nulovou kapacitou je definovaný size query.
        let required = unsafe { (functions.read_system_identity)(std::ptr::null_mut(), 0) };
        if required >= 0 || required == i32::MIN || required < -64 * 1024 {
            return Err(io::Error::other(
                "NativeCore nevrátil velikost system identity",
            ));
        }
        let capacity = required.unsigned_abs();
        if capacity > MAX_SNAPSHOT_BYTES as u32 {
            return Err(io::Error::other("System identity překračuje limit"));
        }
        let capacity = capacity as usize;
        let mut buffer = vec![0_u8; capacity];
        // SAFETY: buffer obsahuje capacity writable bajtů po celou dobu volání.
        let written =
            unsafe { (functions.read_system_identity)(buffer.as_mut_ptr(), capacity as u32) };
        if written < 0 || written as usize >= capacity {
            return Err(io::Error::other("NativeCore nezkopíroval system identity"));
        }
        let text = std::str::from_utf8(&buffer[..written as usize])
            .map_err(|_| io::Error::other("System identity není UTF-8"))?;
        let fields: Vec<&str> = text.split('\t').collect();
        if fields.len() != 5
            || fields
                .iter()
                .any(|field| field.trim().is_empty() || field.contains(['\r', '\n', '\0']))
        {
            return Err(io::Error::other("System identity má neplatná pole"));
        }
        let windows_build = fields[1]
            .parse::<i32>()
            .map_err(|_| io::Error::other("Neplatný Windows build"))?;
        if windows_build <= 0 {
            return Err(io::Error::other("Neplatný Windows build"));
        }
        Ok(Self {
            cpu_name: fields[4].to_owned(),
            windows_build,
        })
    }

    pub(super) fn cpu_identity(&self, processors: i32) -> String {
        format!("{}|{processors}", self.cpu_name.trim().to_uppercase())
    }
}
pub(super) fn logical_processor_count() -> io::Result<i32> {
    // SAFETY: ALL_PROCESSOR_GROUPS je definovaná skupina; API nepřebírá ukazatele.
    let count = unsafe { GetActiveProcessorCount(ALL_PROCESSOR_GROUPS) };
    if count == 0 {
        return Err(io::Error::other("Windows nevrátil žádný aktivní procesor"));
    }
    i32::try_from(count).map_err(|_| io::Error::other("Přetékající počet procesorů"))
}

pub(super) fn read_utf8_snapshot(
    mut invoke: impl FnMut(*mut u8, usize) -> isize,
) -> io::Result<String> {
    let mut capacity = 64 * 1024_usize;
    let mut buffer = vec![0_u8; capacity];
    let written = invoke(buffer.as_mut_ptr(), capacity);
    if written >= 0 {
        let written = written as usize;
        if written > capacity {
            return Err(invalid_data("NativeCore snapshot překračuje buffer"));
        }
        return String::from_utf8(buffer[..written].to_vec())
            .map_err(|_| invalid_data("NativeCore snapshot není UTF-8"));
    }
    let required = invoke(std::ptr::null_mut(), 0);
    if required >= 0 || required == -1 {
        return Err(io::Error::other("NativeCore snapshot není dostupná"));
    }
    capacity = required.unsigned_abs();
    if capacity == 0 {
        return Ok(String::new());
    }
    if capacity > MAX_SNAPSHOT_BYTES {
        return Err(invalid_data("NativeCore snapshot překračuje limit"));
    }
    buffer.resize(capacity, 0);
    let written = invoke(buffer.as_mut_ptr(), capacity);
    if written < 0 || written as usize > capacity {
        return Err(invalid_data("NativeCore snapshot nevrátila platná data"));
    }
    String::from_utf8(buffer[..written as usize].to_vec())
        .map_err(|_| invalid_data("NativeCore snapshot není UTF-8"))
}

pub(super) struct ProcessHistory {
    handle: isize,
    functions: Functions,
}

impl ProcessHistory {
    pub(super) fn new(functions: Functions) -> io::Result<Self> {
        // SAFETY: Export vytváří vlastněný native handle bez argumentů.
        let handle = unsafe { (functions.history_create)() };
        if handle <= 0 {
            return Err(io::Error::other(
                "NativeCore nevytvořil process CPU historii",
            ));
        }
        Ok(Self { handle, functions })
    }

    pub(super) fn snapshot(&mut self) -> io::Result<(Vec<RawProcessRow>, u64)> {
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

    pub(super) fn commit(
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

pub(super) struct Accumulator {
    handle: isize,
    functions: Functions,
}

impl Accumulator {
    pub(super) fn new(functions: Functions) -> io::Result<Self> {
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

    fn pointer(&self) -> *mut c_void {
        self.handle as *mut c_void
    }

    pub(super) fn reset(&mut self) -> io::Result<()> {
        // SAFETY: Handle vlastní tato instance.
        let result = unsafe { (self.functions.accumulator_reset)(self.pointer()) };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::other("NativeCore odmítl reset accumulatoru"))
        }
    }

    pub(super) fn add(&mut self, pid: i32, name: &str, cpu: f64, observed: bool) -> io::Result<()> {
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

    pub(super) fn total(&mut self) -> io::Result<f64> {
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

pub(super) struct DeniedCpuCache {
    handle: isize,
    functions: Functions,
}

impl DeniedCpuCache {
    pub(super) fn new(functions: Functions) -> io::Result<Self> {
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

    fn pointer(&self) -> *mut c_void {
        self.handle as *mut c_void
    }

    pub(super) fn begin_cycle(&mut self, now_ticks: i64) -> io::Result<()> {
        // SAFETY: Handle vlastní tato instance.
        let result = unsafe { (self.functions.denied_begin)(self.pointer(), now_ticks) };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::other("NativeCore odmítl denied CPU cycle"))
        }
    }

    pub(super) fn should_skip(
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
