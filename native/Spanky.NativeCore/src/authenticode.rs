//! Authenticode verification through `wintrust.dll` and `crypt32.dll`.
//!
//! Both modules are loaded explicitly from `System32` and every entry point is
//! resolved by name, so a stray copy in the working directory can never be
//! picked up. Only the verification mechanics live here: the signer-fragment
//! policy and every user-facing string stay with the caller, because a
//! case-insensitive substring decision must keep exactly its managed meaning.

mod api;
mod ffi;
mod metadata;
#[cfg(test)]
mod tests;
mod verify;

pub use ffi::*;
pub use metadata::signer_metadata;
pub use verify::{is_signed, verify};
