//! Pure tweak policy, compatibility, and Windows version matrix evaluation.
//!
//! Mirrors `TweakPolicyService.cs`, `TweakCompatibilityService.cs`, and
//! `TweakVersionMatrixService.cs` with zero OS side effects.

mod codes;
mod compat;
mod evaluate;
mod exports;
#[cfg(test)]
mod tests;
mod text;
mod types;
mod version;
