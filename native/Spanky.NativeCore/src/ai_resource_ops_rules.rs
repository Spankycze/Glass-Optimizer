//! Pure classification, eligibility, monotonic cadence, and restore-planning rules for
//! `BackgroundActivityService.cs`, `AiSystemResourceManagerService.Drivers.cs`,
//! `AiSystemResourceManagerService.Services.cs`, and `AiSystemResourceManagerService.Restore.cs`
//! (Wave 11b, ABI `0x000D8F00`).
//!
//! Split along its seams: the shared unit/flag decoding, the ABI input layouts, the
//! background-preference and startup-locator comparison, the monotonic and wall-clock
//! cadence checks, item and driver classification, the service controller gates, and the
//! task/service restore planners. Every export and its ABI stays unchanged.

mod background;
mod classification;
mod controllers;
mod inputs;
mod intervals;
mod plans;
mod units;

#[cfg(test)]
mod tests;
