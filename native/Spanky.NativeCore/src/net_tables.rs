//! Generated from .NET char.ToUpperInvariant and char.IsLetterOrDigit.
//! Exact per-code-unit parity tables for OrdinalIgnoreCase and letter/digit checks.
//!
//! Split along its seams: the fold table is one module per script under `fold`,
//! which merges them back into `FOLD`, and the letter/digit ranges live in
//! `letter_digit`. Both tables keep their shape, order and length.

mod fold;
mod letter_digit;

pub(crate) use fold::FOLD;
pub(crate) use letter_digit::LETTER_DIGIT;
