use super::*;

/// Read-only task verdict mirroring the managed `TaskRegistrationVerdict`:
/// `Absent` means a trusted source confirmed the task does not exist, so
/// creation may proceed; `Unverifiable` keeps the fail-closed behaviour for
/// tasks the caller could not actually see.
pub(crate) fn task_registration_verdict(
    native: &NativeCore,
    runner: &ProcessRunner,
    name: &str,
    cancellation: &CancellationToken,
) -> io::Result<TaskRegistrationVerdict> {
    if let Some(state) = native.get_task_state(name) {
        return Ok(if state.registered {
            TaskRegistrationVerdict::Present
        } else {
            TaskRegistrationVerdict::Absent
        });
    }
    let query = runner.run(
        "schtasks.exe",
        &["/Query", "/TN", name, "/FO", "LIST"],
        Some(Duration::from_secs(5)),
        cancellation,
    )?;
    Ok(if query.success() {
        TaskRegistrationVerdict::Present
    } else {
        TaskRegistrationVerdict::Unverifiable
    })
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub(crate) enum TaskRegistrationVerdict {
    Present,
    Absent,
    Unverifiable,
}

pub(crate) fn cleanup_legacy_watchdog_tasks(
    native: &NativeCore,
    runner: &ProcessRunner,
    cancellation: &CancellationToken,
) {
    if !process::is_elevated().unwrap_or(false) {
        return;
    }
    for name in LEGACY_WATCHDOG_TASKS {
        if cancellation.is_cancelled() {
            return;
        }
        if native.delete_task(name) == 0 {
            match native.get_task_xml(name) {
                TaskXmlRead::Missing => continue,
                TaskXmlRead::Found(_) => {}
                // Do not retry a mutation when its read-back is unverifiable.
                TaskXmlRead::Refused(_) | TaskXmlRead::NoVerdict => continue,
            }
        }
        let _ = runner.run(
            "schtasks.exe",
            &["/Delete", "/TN", name, "/F"],
            Some(Duration::from_secs(3)),
            cancellation,
        );
    }
}
