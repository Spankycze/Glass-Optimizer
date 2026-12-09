//! Task definitions as UTF-16 little-endian rows: one definition per call and a
//! batch that opens each folder once.

use windows::core::BSTR;
use windows::Win32::System::TaskScheduler::ITaskFolder;

use super::connection::connect;
use super::names::{split_name, split_names, RUNTIME_MAX_NAMES, RUNTIME_MAX_NAME_UNITS};
use super::XML_ROW_NO_VERDICT;

/// Largest task definition the export will hand over. A definition this long
/// cannot come from the scheduler, so refusing it is safer than truncating.
const MAX_XML_BYTES: usize = 1024 * 1024;

/// Header of one batched XML row: the status `i32` and the payload length `i32`.
pub(super) const XML_ROW_HEADER: usize = 8;

/// Ceiling for one whole batch, so a caller can never be asked to reserve an
/// unbounded buffer because somebody registered a huge definition.
const MAX_XML_BATCH_BYTES: usize = 16 * 1024 * 1024;

/// Outcome of one task-XML read. `NoVerdict` is reserved for a failure that says
/// nothing about the task itself (no scheduler, an unusable name, an empty
/// definition), so the caller keeps its managed behaviour instead of mistaking
/// a hole in this read for a missing or corrupted task.
pub enum XmlOutcome {
    /// The scheduler returned a UTF-16 definition, copied verbatim.
    Found(Vec<u8>),
    /// A folder, task or property call carried this scheduler HRESULT.
    Hresult(i32),
    /// This reader cannot answer.
    NoVerdict,
}

/// Reads one task definition through the typed `IRegisteredTask::Xml` slot.
///
/// The guard and restore paths compared this XML before any destructive action,
/// so the string must be exactly what the managed `dynamic` read produced; the
/// definition travels as UTF-16 little-endian for that reason, which also keeps
/// non-ASCII arguments and lone surrogates intact.
pub unsafe fn xml(name: *const u16) -> XmlOutcome {
    let Some(name) = crate::read_bounded_utf16(name, RUNTIME_MAX_NAME_UNITS) else {
        return XmlOutcome::NoVerdict;
    };
    let Some((folder_path, leaf)) = split_name(&name) else {
        return XmlOutcome::NoVerdict;
    };
    let Some((_apartment, service)) = connect() else {
        return XmlOutcome::NoVerdict;
    };
    let folder = match unsafe { service.GetFolder(&BSTR::from(folder_path)) } {
        Ok(folder) => folder,
        Err(error) => return XmlOutcome::Hresult(error.code().0),
    };
    let task = match unsafe { folder.GetTask(&BSTR::from(leaf)) } {
        Ok(task) => task,
        Err(error) => return XmlOutcome::Hresult(error.code().0),
    };
    let definition = match unsafe { task.Xml() } {
        Ok(definition) => definition,
        Err(error) => return XmlOutcome::Hresult(error.code().0),
    };
    let wide: &[u16] = &definition;
    if wide.is_empty() || wide.len() * 2 > MAX_XML_BYTES {
        return XmlOutcome::NoVerdict;
    }
    XmlOutcome::Found(
        wide.iter()
            .flat_map(|unit| unit.to_le_bytes())
            .collect::<Vec<u8>>(),
    )
}

/// Opens each folder once and reads every definition through the same typed
/// `IRegisteredTask::Xml` slot [`xml`] uses, in the order the names arrived.
/// `None` means the scheduler itself could not be reached.
///
/// The guard reads a Logon and a Boot definition back to back, and the preflight
/// re-checks both before every destructive step, so each pair used to pay two
/// `CoCreateInstance` plus `Connect` round-trips. One connection answers both.
unsafe fn xml_rows(names: &[String]) -> Option<Vec<(i32, Vec<u8>)>> {
    let (_apartment, service) = connect()?;
    let mut folders: Vec<(String, windows::core::Result<ITaskFolder>)> = Vec::new();
    let mut rows: Vec<(i32, Vec<u8>)> = Vec::with_capacity(names.len());
    for name in names {
        let Some((folder_path, leaf)) = split_name(name) else {
            rows.push((XML_ROW_NO_VERDICT, Vec::new()));
            continue;
        };
        if !folders.iter().any(|(cached, _)| cached == folder_path) {
            let opened = unsafe { service.GetFolder(&BSTR::from(folder_path)) };
            folders.push((folder_path.to_string(), opened));
        }
        let folder = match folders.iter().find(|(cached, _)| cached == folder_path) {
            Some((_, Ok(folder))) => folder.clone(),
            Some((_, Err(error))) => {
                rows.push((error.code().0, Vec::new()));
                continue;
            }
            None => {
                rows.push((XML_ROW_NO_VERDICT, Vec::new()));
                continue;
            }
        };
        let task = match unsafe { folder.GetTask(&BSTR::from(leaf)) } {
            Ok(task) => task,
            Err(error) => {
                rows.push((error.code().0, Vec::new()));
                continue;
            }
        };
        let definition = match unsafe { task.Xml() } {
            Ok(definition) => definition,
            Err(error) => {
                rows.push((error.code().0, Vec::new()));
                continue;
            }
        };
        // The single-name reader refuses an empty or absurd definition instead
        // of reporting it as a read, so the batch must refuse it the same way or
        // the two paths would disagree on the same task.
        let wide: &[u16] = &definition;
        if wide.is_empty() || wide.len() * 2 > MAX_XML_BYTES {
            rows.push((XML_ROW_NO_VERDICT, Vec::new()));
            continue;
        }
        rows.push((
            0,
            wide.iter()
                .flat_map(|unit| unit.to_le_bytes())
                .collect::<Vec<u8>>(),
        ));
    }
    Some(rows)
}

/// Reads a batch of task definitions over one scheduler connection.
///
/// Each row is `i32` status, `i32` payload length and that many UTF-16
/// little-endian bytes. A status of `0` carries the definition, any scheduler
/// HRESULT carries no payload, and [`XML_ROW_NO_VERDICT`] marks the names this
/// reader will not judge so the caller reads them its own way.
///
/// Returns `0` when every row fitted, `-(needed)` when the caller must retry with
/// `needed` bytes, `87` for unusable arguments and `-1` when the scheduler was
/// unreachable or the batch exceeded the ceiling.
///
/// # Safety
/// `list` must expose `units` readable UTF-16 units forming exactly `count`
/// NUL-terminated names, and `out` must be writable for `capacity` bytes.
pub unsafe fn xml_batch(
    list: *const u16,
    units: i32,
    count: i32,
    out: *mut u8,
    capacity: i32,
) -> i32 {
    if list.is_null()
        || out.is_null()
        || count <= 0
        || units <= 0
        || capacity < 0
        || count > RUNTIME_MAX_NAMES
        || units as usize > RUNTIME_MAX_NAMES as usize * (RUNTIME_MAX_NAME_UNITS + 1)
    {
        return 87;
    }
    let Some(names) = split_names(
        std::slice::from_raw_parts(list, units as usize),
        count as usize,
    ) else {
        return 87;
    };
    let Some(rows) = xml_rows(&names) else {
        return -1;
    };
    let needed: usize = rows
        .iter()
        .map(|(status, payload)| XML_ROW_HEADER + if *status == 0 { payload.len() } else { 0 })
        .sum();
    if needed > MAX_XML_BATCH_BYTES {
        return -1;
    }
    if needed > capacity as usize {
        return -(needed as i32);
    }
    let mut at = 0usize;
    for (status, payload) in rows {
        let len = if status == 0 { payload.len() } else { 0 };
        std::ptr::write_unaligned(out.add(at).cast::<i32>(), status);
        std::ptr::write_unaligned(out.add(at + 4).cast::<i32>(), len as i32);
        if len != 0 {
            std::ptr::copy_nonoverlapping(payload.as_ptr(), out.add(at + XML_ROW_HEADER), len);
        }
        at += XML_ROW_HEADER + len;
    }
    0
}
