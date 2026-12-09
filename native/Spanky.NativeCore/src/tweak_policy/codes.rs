//! Published execution, risk, verdict and compatibility codes.

pub(super) const MAX_TEXT_UNITS: usize = 4_096;

/// Default upper Windows build validated by Optimizer (`TweakVersionMatrixService.OptimizerTestedThroughBuild`).
pub const OPTIMIZER_TESTED_THROUGH_BUILD: i32 = 26_300;

/// `TweakExecutionState` values matching `Models/TweakDefinition.cs`.
pub const EXEC_UNSUPPORTED: i32 = 0;
#[allow(dead_code)]
pub const EXEC_NOT_APPLIED: i32 = 1;
#[allow(dead_code)]
pub const EXEC_APPLIED: i32 = 2;
pub const EXEC_FAILED: i32 = 3;
pub const EXEC_REQUIRES_RESTART: i32 = 4;
pub const EXEC_REQUIRES_ELEVATION: i32 = 5;

/// `TweakRisk` values matching `Models/TweakRisk.cs`.
pub const RISK_SAFE: i32 = 0;
#[allow(dead_code)]
pub const RISK_OPTIONAL: i32 = 1;
pub const RISK_ADVANCED: i32 = 2;

/// `TweakViewMode` values matching `Services/TweakPolicyService.cs`.
pub const VIEW_MODE_MANUAL: i32 = 0;
pub const VIEW_MODE_DIAGNOSTICS: i32 = 1;

/// Verdict codes returned in [`TweakPolicyEval::verdict_code`].
pub const VERDICT_MANUAL: i32 = 0;
pub const VERDICT_NEEDS_REVALIDATION: i32 = 1;
pub const VERDICT_CHECKING: i32 = 2;
pub const VERDICT_REQUIRES_ELEVATION: i32 = 3;
pub const VERDICT_UNSUPPORTED: i32 = 4;
pub const VERDICT_REQUIRES_RESTART: i32 = 5;
pub const VERDICT_NEEDS_ATTENTION: i32 = 6;
pub const VERDICT_RECOMMENDED: i32 = 7;
pub const VERDICT_ADVANCED: i32 = 8;

/// Static compatibility status codes returned by [`spanky_tweak_compat_check_static`].
pub const COMPAT_STATIC_SUPPORTED: i32 = 0;
pub const COMPAT_STATIC_BUILD_TOO_LOW: i32 = 1;
pub const COMPAT_STATIC_MISSING_PS_MMAGENT: i32 = 2;

/// Hardware scope compatibility status codes returned by [`spanky_tweak_compat_check_hardware_scope`].
pub const COMPAT_HW_SUPPORTED: i32 = 0;
pub const COMPAT_HW_GPU_MISMATCH: i32 = 1;
pub const COMPAT_HW_SCOPE_NOT_FOUND: i32 = 2;

/// Bitmask flags for `hw_flags` passed to [`spanky_tweak_compat_check_hardware_scope`].
pub const HW_FLAG_BLUETOOTH: u32 = 1 << 0;
pub const HW_FLAG_OPTICAL: u32 = 1 << 1;
pub const HW_FLAG_SERIAL: u32 = 1 << 2;
pub const HW_FLAG_FLOPPY: u32 = 1 << 3;
pub const HW_FLAG_NETWORK: u32 = 1 << 4;

/// Version matrix status codes returned in [`TweakVersionMatrixResult::status_code`].
pub const VERSION_UNSUPPORTED: u8 = 0;
pub const VERSION_SUPPORTED_TESTED: u8 = 1;
pub const VERSION_SUPPORTED_NEWER: u8 = 2;
