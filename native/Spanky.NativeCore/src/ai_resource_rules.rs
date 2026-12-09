//! Pure policy, admission, cadence, BOM, and health-aggregation rules for
//! `AiSystemResourceManagerService.cs`, `AiSystemResourceManagerService.Tick.cs`,
//! and `AiSystemResourceManagerService.Blocked.cs` (Wave 10, ABI `0x000D8E00`).
//!
//! Split along its seams: the BOM/action-kind text classification, the tick gates, the
//! timing cadence checks, and the managed health-count/task-name rules. Every export
//! and its ABI stays unchanged.

mod rules {
    pub(super) mod cadence;
    pub(super) mod gates;
    pub(super) mod tasks;
    pub(super) mod text;
}

#[cfg(test)]
mod tests;

const MAX_TEXT_UNITS: usize = 32_767;

fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}
