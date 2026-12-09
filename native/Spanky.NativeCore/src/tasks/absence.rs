//! The scheduler HRESULTs that mean a name is not registered and the read
//! superset the managed reader compares them against.

use super::SCHED_E_NOT_FOUND;

/// HRESULT from the scheduler headers for a task that was never registered.
const SCHED_E_TASK_NOT_FOUND: i32 = 0x8004_1325u32 as i32;

/// Win32 `ERROR_FILE_NOT_FOUND` as an HRESULT. Measured on this machine: this is
/// what `ITaskFolder::GetTask` and `ITaskFolder::DeleteTask` actually answer for
/// a name the scheduler never registered, and `ITaskService::GetFolder` answers
/// it for a folder that does not exist. The task store is a directory of XML
/// documents, so the missing object surfaces as a missing file rather than as
/// the header constant, which the shipped library never matched.
const WIN32_FILE_NOT_FOUND: i32 = 0x8007_0002u32 as i32;

/// Win32 `ERROR_PATH_NOT_FOUND` as an HRESULT: the folder half of a `/TN` name is
/// not registered, so no task can live under it. The managed reader has counted
/// this as absence all along, so the native reader has to as well or the two
/// disagree about the same row.
const WIN32_PATH_NOT_FOUND: i32 = 0x8007_0003u32 as i32;

/// `SCHED_E_UNKNOWN_OBJECT` from the scheduler headers: the object behind the
/// name cannot be resolved. Already an accepted absence on the managed side.
const SCHED_E_UNKNOWN_OBJECT: i32 = 0x8004_130Fu32 as i32;

/// Tells "this name is not registered" from "the scheduler refused to answer".
///
/// A folder that does not exist can hold no task, so its `GetFolder` failure is
/// absence as much as a failed `GetTask` is. Access denied, an unreachable
/// service and every other failure stay outside this set so a caller keeps its
/// own path instead of concluding that a task it cannot see is missing.
///
/// This is the READ superset: it answers "may this row be left out of the
/// inventory". The managed side keeps it in
/// `src/SpankyhoOptimizer/Services/TaskSchedulerComService.cs`
/// (`IsMissingTaskError`), which the batched runtime reader compares these raw
/// scheduler HRESULTs against; a code listed on only one side silently drops the
/// whole batch to the live COM reader. The two codes this file added in this batch
/// (`ERROR_PATH_NOT_FOUND`, `SCHED_E_UNKNOWN_OBJECT`) were already accepted absences
/// on the managed read path, and `SCHED_E_NOT_FOUND`/`SCHED_E_TASK_NOT_FOUND` were
/// already in this function before it, so the released export behavior does not
/// change.
///
/// Destructive managed decisions do NOT read this set: they use the narrower
/// `IsProvablyAbsentTaskError` trio, because a scheduler that answers the generic
/// `ERROR_NOT_FOUND` may be answering about an unreached folder or a stale collection
/// entry rather than about the task.
pub(super) fn is_absence(code: i32) -> bool {
    code == WIN32_FILE_NOT_FOUND
        || code == WIN32_PATH_NOT_FOUND
        || code == SCHED_E_NOT_FOUND
        || code == SCHED_E_TASK_NOT_FOUND
        || code == SCHED_E_UNKNOWN_OBJECT
}
