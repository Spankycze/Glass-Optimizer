use std::io;

use windows::Win32::Foundation::HMODULE;

use crate::adaptive_power_types::{
    parse_process_snapshot, parse_reduced_summary, RawProcessRow, ReducedSummary,
};

use super::load::{missing, symbol};
use super::snapshot::read_utf8_snapshot;

type Create = unsafe extern "C" fn() -> isize;
type Destroy = unsafe extern "C" fn(isize);
type Reset = unsafe extern "C" fn(isize) -> i32;
type Snapshot = unsafe extern "C" fn(isize, *mut u8, usize, u8, u8, i32, *mut u64) -> isize;
type Summary =
    unsafe extern "C" fn(isize, *mut u8, usize, u8, u8, i32, f64, i32, *mut u64) -> isize;
type Commit = unsafe extern "C" fn(isize, u64, *const u8, i32, i32) -> i32;

#[derive(Clone)]
pub(super) struct Functions {
    create: Create,
    destroy: Destroy,
    reset: Reset,
    snapshot: Snapshot,
    summary: Summary,
    commit: Commit,
}

impl Functions {
    pub(super) fn load(module: HMODULE) -> io::Result<Self> {
        Ok(Self {
            create: symbol(module, "spanky_process_cpu_history_create")
                .ok_or_else(|| missing("spanky_process_cpu_history_create"))?,
            destroy: symbol(module, "spanky_process_cpu_history_destroy")
                .ok_or_else(|| missing("spanky_process_cpu_history_destroy"))?,
            reset: symbol(module, "spanky_process_cpu_history_reset")
                .ok_or_else(|| missing("spanky_process_cpu_history_reset"))?,
            snapshot: symbol(module, "spanky_get_adaptive_process_cpu_snapshot_utf8")
                .ok_or_else(|| missing("spanky_get_adaptive_process_cpu_snapshot_utf8"))?,
            summary: symbol(module, "spanky_get_adaptive_process_load_summary_binary")
                .ok_or_else(|| missing("spanky_get_adaptive_process_load_summary_binary"))?,
            commit: symbol(module, "spanky_process_cpu_history_commit")
                .ok_or_else(|| missing("spanky_process_cpu_history_commit"))?,
        })
    }
}

pub struct ProcessCpuHistory {
    handle: isize,
    functions: Functions,
    summary_capacity: usize,
}

impl ProcessCpuHistory {
    pub(super) fn create(functions: Functions) -> io::Result<Self> {
        // SAFETY: Export vytváří vlastněný native handle bez argumentů.
        let handle = unsafe { (functions.create)() };
        if handle <= 0 {
            return Err(io::Error::other(
                "NativeCore nevytvořil process CPU historii",
            ));
        }
        Ok(Self {
            handle,
            functions,
            summary_capacity: 16 * 1024,
        })
    }

    pub(crate) fn reset(&mut self) -> io::Result<()> {
        // SAFETY: Handle vlastní tato instance.
        if unsafe { (self.functions.reset)(self.handle) } == 1 {
            Ok(())
        } else {
            Err(io::Error::other(
                "NativeCore odmítl reset process CPU historie",
            ))
        }
    }

    pub(crate) fn snapshot(
        &mut self,
        comparable_window: bool,
        refresh_names: bool,
        foreground_pid: i32,
    ) -> io::Result<(Vec<RawProcessRow>, u64)> {
        let mut preparation_id = 0_u64;
        let text = read_utf8_snapshot(|buffer, capacity| unsafe {
            (self.functions.snapshot)(
                self.handle,
                buffer,
                capacity,
                u8::from(comparable_window),
                u8::from(refresh_names),
                foreground_pid,
                &mut preparation_id,
            )
        })?;
        if preparation_id == 0 {
            return Err(io::Error::other("Process CPU snapshot nemá preparation ID"));
        }
        Ok((parse_process_snapshot(&text)?, preparation_id))
    }

    pub(crate) fn summary(
        &mut self,
        comparable_window: bool,
        refresh_names: bool,
        foreground_pid: i32,
        elapsed_seconds: f64,
        logical_processors: i32,
    ) -> io::Result<(ReducedSummary, u64)> {
        const MAX_CAPACITY: usize = 1024 * 1024;
        if foreground_pid < 0
            || !elapsed_seconds.is_finite()
            || elapsed_seconds <= 0.0
            || logical_processors <= 0
            || self.summary_capacity == 0
            || self.summary_capacity > MAX_CAPACITY
        {
            return Err(io::Error::new(
                io::ErrorKind::InvalidInput,
                "Neplatné argumenty process CPU summary",
            ));
        }
        let mut preparation_id = 0_u64;
        for _ in 0..2 {
            let mut buffer = vec![0_u8; self.summary_capacity];
            // SAFETY: Buffer a preparation ID žijí po celé volání; kapacita je v bajtech.
            let written = unsafe {
                (self.functions.summary)(
                    self.handle,
                    buffer.as_mut_ptr(),
                    buffer.len(),
                    u8::from(comparable_window),
                    u8::from(refresh_names),
                    foreground_pid,
                    elapsed_seconds,
                    logical_processors,
                    &mut preparation_id,
                )
            };
            if written < -1 {
                let required = written.unsigned_abs();
                if required == 0 || required > MAX_CAPACITY {
                    return Err(io::Error::other("Process CPU summary překračuje limit"));
                }
                self.summary_capacity = required;
                continue;
            }
            if written <= 0 || written as usize > buffer.len() || preparation_id == 0 {
                return Err(io::Error::other(
                    "Process CPU summary nevrátila platná data",
                ));
            }
            let summary = parse_reduced_summary(&buffer[..written as usize])?;
            return Ok((summary, preparation_id));
        }
        Err(io::Error::other(
            "Process CPU summary se nevešla do dvou pokusů",
        ))
    }

    pub(crate) fn commit(
        &mut self,
        preparation_id: u64,
        retained: &[u8],
        row_count: i32,
    ) -> io::Result<()> {
        if preparation_id == 0 || retained.len() > i32::MAX as usize || row_count < 0 {
            return Err(io::Error::new(
                io::ErrorKind::InvalidInput,
                "Neplatný process CPU commit",
            ));
        }
        // SAFETY: Handle vlastní tato instance; retained buffer žije po celé volání.
        let result = unsafe {
            (self.functions.commit)(
                self.handle,
                preparation_id,
                retained.as_ptr(),
                retained.len() as i32,
                row_count,
            )
        };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::other("NativeCore odmítl process CPU commit"))
        }
    }
}

impl Drop for ProcessCpuHistory {
    fn drop(&mut self) {
        // SAFETY: Handle vlastní tato instance a je uvolněn právě jednou.
        unsafe { (self.functions.destroy)(self.handle) };
    }
}
