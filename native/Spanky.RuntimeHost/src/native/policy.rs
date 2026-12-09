use std::io;

pub(super) fn verdict(value: i32) -> io::Result<bool> {
    match value {
        0 => Ok(false),
        1 => Ok(true),
        _ => Err(io::Error::new(
            io::ErrorKind::InvalidData,
            format!("NativeCore policy returned invalid verdict {value}"),
        )),
    }
}

/// XML absence can authorize task registration, so only the same provable
/// absence trio as managed `IsProvablyAbsentTaskError` is accepted here.
/// Generic ERROR_NOT_FOUND and SCHED_E_TASK_NOT_FOUND remain refusals: unlike
/// the wider inventory-read set, an unreadable definition must not authorize
/// overwriting a task, even under our own task name.
pub(super) fn is_missing_task_hresult(value: i32) -> bool {
    const FILE_NOT_FOUND: i32 = 0x8007_0002_u32 as i32;
    const PATH_NOT_FOUND: i32 = 0x8007_0003_u32 as i32;
    const SCHED_E_UNKNOWN_OBJECT: i32 = 0x8004_130F_u32 as i32;
    matches!(
        value,
        FILE_NOT_FOUND | PATH_NOT_FOUND | SCHED_E_UNKNOWN_OBJECT
    )
}
