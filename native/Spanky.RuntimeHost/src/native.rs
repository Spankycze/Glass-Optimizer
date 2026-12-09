//! NativeCore DLL bridge behind the RuntimeHost FFI.
//!
//! Split along its seams: export lookup and the ABI version in `exports`, the
//! loaded module and handle lifetime in `load`, UTF-8 snapshot reads in
//! `snapshot`, session policy in `policy`, watchdog exports in `watchdog`,
//! scheduler task exports in `tasks`, HID and Lian Li hardware in `hardware`
//! and fan curve/AI fan exports in `fan`. Every export, ABI layout and error
//! message stays unchanged.

mod exports;
mod fan;
mod hardware;
mod load;
mod policy;
pub(crate) mod power;
pub(crate) mod process;
mod smart;
mod snapshot;
mod tasks;
mod watchdog;

use exports::{missing, symbol, wide};
use policy::verdict;
use snapshot::read_utf8_snapshot;

pub use exports::MIN_ABI;
pub use hardware::LianLiReadResult;
pub use load::NativeCore;
pub use smart::{SmartBaseline, SmartInput, SmartOutput, SmartState};
pub use tasks::{TaskState, TaskXmlRead};

pub(crate) use power::AiCpuLoadSource;
pub use power::AiWorkloadClass;

#[cfg(test)]
mod tests;
