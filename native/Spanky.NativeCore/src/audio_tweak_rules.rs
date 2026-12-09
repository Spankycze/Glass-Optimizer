//! Pure validation and strict RFC 8259 JSON parsing rules for AudioEnhancementsTweakService
//! ownership journals and trusted MMDevices endpoint paths.
//! Ownership state transitions remain in `audio_enhancements_ownership.rs` and Win32 registry
//! enumeration remains in `audio_endpoints.rs`.
//!
//! Split along its seams: the status codes, the UTF-8 out-buffer writer, trusted endpoint path
//! validation, the strict JSON scanner, journal parsing, and the FFI exports. Every export
//! and its ABI stays unchanged.

mod buffer;
mod codes;
mod endpoint;
mod exports;
mod journal;
mod json;

#[cfg(test)]
mod tests;
