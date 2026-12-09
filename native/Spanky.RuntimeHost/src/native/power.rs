//! AI power policy exports behind the RuntimeHost FFI.
//!
//! Split along its seams: raw export pointers in `ffi`, the workload and
//! CPU-load enums in `types`, plan/EPP/Boost wrappers in `scheme`, due-timer
//! predicates in `schedule`, adaptive scan and process CPU evidence in
//! `adaptive`, foreground/input/battery/CPU readers in `device`, workload
//! classification and CPU-load selection in `workload` and the owned workload
//! stabilizer in `stabilizer`. Every export, ABI layout and error message
//! stays unchanged.

mod adaptive;
mod device;
mod ffi;
mod schedule;
mod scheme;
mod stabilizer;
mod types;
mod workload;

pub(super) use ffi::Functions;
pub use stabilizer::WorkloadStabilizer;
pub(crate) use types::AiCpuLoadSource;
pub use types::AiWorkloadClass;

#[cfg(test)]
mod tests;
