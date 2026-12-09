//! Pure decision, batch validation, state-transition and classification rules
//! for TweakEngine (Part02: ApplyCoreAsync and RestoreOriginalCoreAsync).
//!
//! Split along its seams: the codes and the transition struct they write live
//! in `codes`, the pure rules in `decisions`, and the exports in `exports`.
//! Every export and its ABI stays unchanged.

mod codes;
mod decisions;
mod exports;

#[cfg(test)]
mod tests;
