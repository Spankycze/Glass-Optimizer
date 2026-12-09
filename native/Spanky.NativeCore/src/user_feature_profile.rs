//! Pure user feature profile validation, fail-closed metadata identity checks,
//! cache-reuse rules, bounded UTF-8/BOM checks, key matching, and canonicalization.
//!
//! Mirrors the stateless logic in `Services/UserFeatureProfileService.cs`
//! with zero filesystem, JSON, or lease side effects.
//!
//! Split along its seams: the metadata stamps and identity/cache rules live in
//! `metadata`, the raw byte limits and read-failure policy in `raw`, the feature
//! key rules in `keys`, the canonicalization export in `canonical` and the tests
//! in `tests`. Every export and its answer stays unchanged.

mod canonical;
mod keys;
mod metadata;
mod raw;

#[cfg(test)]
mod tests;
