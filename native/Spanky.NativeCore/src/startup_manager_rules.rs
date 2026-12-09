//! Pure startup-manager admission, elevation, delta and rollback rules for
//! `StartupManagerService`, plus the `extern "C"` exports backing `RustNativeCore`.
//!
//! Split along its seams: the rule predicates, the delta baseline/decode/compare, the FFI
//! exports and their tests. Every export and its ABI stays unchanged.

mod delta;
mod exports;
mod rules;

#[cfg(test)]
mod tests;
