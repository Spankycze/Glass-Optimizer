//! Task Scheduler inventory and the task mutations, through typed COM interfaces.
//!
//! The managed walk drove every property through `dynamic`, so each `Path`,
//! `Enabled` and `Xml` read paid a DLR binder lookup plus an
//! `IDispatch::GetIDsOfNames` round-trip before the COM call itself. The typed
//! interfaces here call the vtable slot directly, every collection is drained
//! through `IEnumVARIANT` in chunks instead of one `Item` dispatch per entry,
//! and the task XML is scanned inside the BSTR the scheduler already allocated,
//! so a full task definition never becomes a managed string.
//!
//! The inventory path writes nothing: only `Connect`, `GetFolder`, `GetTasks`,
//! `GetFolders`, enumeration, `Path`, `Enabled`, `State`, `NextRunTime`,
//! `LastRunTime` and `Xml` are called. The entry
//! points below reach the same scheduler through the interfaces `schtasks.exe`
//! uses, so registering, removing, enabling and reading back a task no longer
//! needs a process, and a refused call carries an HRESULT instead of an exit code.
//!
//! Split along its seams: the shared connection in `connection`, the absence set
//! in `absence`, the definition scan in `definition`, the read-only walk in
//! `inventory`, name splitting in `names`, the single-name entry points in
//! `single`, the runtime rows in `runtime`, the definition rows in `xml` and the
//! checked enable batch in `enable`. Every export and its ABI stays unchanged.

mod absence;
mod connection;
mod definition;
mod enable;
mod inventory;
mod names;
mod runtime;
mod single;
mod xml;

pub use self::enable::set_enabled_checked;
pub use self::inventory::read_inventory;
pub use self::runtime::runtime_rows;
pub use self::single::{delete, register_from_xml, set_enabled, state};
pub use self::xml::{xml, xml_batch, XmlOutcome};

/// HRESULT the scheduler answers for a task or folder that is not registered.
/// A caller that only tolerates absence needs to distinguish it from a refused
/// read, because `schtasks` reported both as a non-zero exit.
pub const SCHED_E_NOT_FOUND: i32 = 0x8007_0490u32 as i32;

/// Bytes of one row the batched runtime read writes: `i32` status, `u32` flags
/// and the two `DATE` values, each eight bytes wide.
pub const RUNTIME_ROW_BYTES: usize = 24;

/// Bytes of one checked-enable row: a `u32` input index, a `u32` verdict and the
/// `i32` scheduler HRESULT that produced it.
pub const ENABLE_ROW_BYTES: usize = 12;

/// Row status meaning "this reader cannot answer for this name". It is not a
/// scheduler HRESULT, and the caller must fall back to its own COM read for that
/// one name rather than read it as absence or as a refusal.
pub const XML_ROW_NO_VERDICT: i32 = 0x4000_0001;

#[cfg(test)]
use self::absence::is_absence;
#[cfg(test)]
use self::definition::{contains_marker, find_marker, fold, startup_command};
#[cfg(test)]
use self::enable::{write_enable_row, ENABLE_CANCELLED, ENABLE_ROLLBACK_FAILED};
#[cfg(test)]
use self::names::{
    split_managed_path, split_name, split_names, RUNTIME_MAX_NAMES, RUNTIME_MAX_NAME_UNITS,
};
#[cfg(test)]
use self::runtime::write_row;
#[cfg(test)]
use self::xml::XML_ROW_HEADER;

#[cfg(test)]
mod tests;
