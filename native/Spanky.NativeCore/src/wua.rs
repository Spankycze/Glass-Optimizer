//! Windows Update driver inventory through typed COM interfaces.
//!
//! The managed query paid a DLR binder lookup per property per row and
//! re-resolved `result.Updates.Count` in every loop condition, so one update
//! cost about eight dispatch lookups. Here the session, searcher, result and
//! collection are called through their vtable slots, and the driver fields come
//! from `IWindowsDriverUpdate`, which the same object implements.
//!
//! Resolving those members by name is not an option: `IDispatch::GetIDsOfNames`
//! answers `DISP_E_UNKNOWNNAME` for `DriverClass`, `DriverManufacturer` and
//! `DriverVerDate` on the update object at every locale, including the neutral
//! one, so a port that kept the late-bound route would fail closed on a machine
//! where the managed reader works. The typed interface was measured against that
//! reader and produced the identical class, manufacturer and date.
//!
//! The date is handed back as the raw OLE `f64` and formatted in the managed
//! layer: the binder turned a `VT_DATE` into a `DateTime` and `Convert.ToString`
//! rendered it with the current culture, which only the caller can reproduce.
//!
//! Pure read. Nothing is downloaded, accepted, installed or hidden, and any
//! answer this module cannot prove identical to the managed one is refused whole,
//! so the caller falls back instead of guessing.

use std::fmt::Write as _;

use windows::core::{Interface, BSTR, PCWSTR};
use windows::Win32::System::Com::{
    CLSIDFromProgID, CoCreateInstance, CLSCTX_INPROC_SERVER, CLSCTX_LOCAL_SERVER,
};
use windows::Win32::System::UpdateAgent::{
    IUpdate, IUpdateCollection, IUpdateSession, IWindowsDriverUpdate,
};

use crate::cim_read::ComApartment;
use crate::reg_values::cell;

/// The exact criteria string the managed query passed to `Search`.
const SEARCH_CRITERIA: &str = "IsInstalled=0 and Type='Driver'";

/// Ceiling on enumerated updates. A search that somehow exceeds it yields no
/// verdict rather than a truncated list that reads as the complete inventory.
const MAX_UPDATES: usize = 512;

/// Byte ceiling for the encoded rows.
const MAX_OUTPUT_BYTES: usize = 2 * 1024 * 1024;

fn open_session() -> Option<(ComApartment, IUpdateSession)> {
    let apartment = ComApartment::initialize()?;
    let progid: Vec<u16> = "Microsoft.Update.Session"
        .encode_utf16()
        .chain(std::iter::once(0))
        .collect();
    let clsid = unsafe { CLSIDFromProgID(PCWSTR(progid.as_ptr())) }.ok()?;
    let session: IUpdateSession =
        unsafe { CoCreateInstance(&clsid, None, CLSCTX_INPROC_SERVER | CLSCTX_LOCAL_SERVER) }
            .ok()?;
    Some((apartment, session))
}

/// A BSTR the caller owns: the CLR trims trailing NULs when it marshals one, and
/// an unallocated string is an empty one.
fn wide(value: &BSTR) -> String {
    String::from_utf16_lossy(value)
        .trim_end_matches('\0')
        .to_string()
}

/// One update as `TITLE\tCLASS\tMANUFACTURER\tVERDATE\n`, or `None` when a field
/// could differ from what the managed query produced. The date cell is `-` for a
/// member that threw or held no value, because the managed reader rendered that
/// as an empty string too.
fn row(update: &IUpdate) -> Option<String> {
    let driver: IWindowsDriverUpdate = update.cast().ok()?;
    let title = wide(&unsafe { update.Title() }.ok()?);
    let class = wide(&unsafe { driver.DriverClass() }.ok()?);
    let manufacturer = wide(&unsafe { driver.DriverManufacturer() }.ok()?);
    let date = match unsafe { driver.DriverVerDate() } {
        // `FromOADate` of a non-finite value throws, and the managed reader
        // caught that as an empty string.
        Ok(value) if value.is_finite() => cell(Some(value.to_string())),
        _ => cell(None),
    };
    let mut line = String::with_capacity(title.len() + class.len() + manufacturer.len() + 16);
    let _ = writeln!(
        line,
        "{}\t{}\t{}\t{}",
        cell(Some(title)),
        cell(Some(class)),
        cell(Some(manufacturer)),
        date
    );
    Some(line)
}

/// Encodes the whole driver-update list as UTF-8 TSV rows.
pub fn driver_updates_tsv() -> Option<String> {
    let (_apartment, session) = open_session()?;
    let searcher = unsafe { session.CreateUpdateSearcher() }.ok()?;
    let criteria = BSTR::from(SEARCH_CRITERIA);
    let result = unsafe { searcher.Search(&criteria) }.ok()?;
    let updates: IUpdateCollection = unsafe { result.Updates() }.ok()?;
    let total = unsafe { updates.Count() }.ok()?;
    if total < 0 || total as usize > MAX_UPDATES {
        return None;
    }
    let mut output = String::new();
    for index in 0..total {
        let update = unsafe { updates.get_Item(index) }.ok()?;
        let line = row(&update)?;
        if output.len() + line.len() > MAX_OUTPUT_BYTES {
            return None;
        }
        output.push_str(&line);
    }
    Some(output)
}
