//! AI journal FFI: evidence queries, cloud learning merge, recovery readback,
//! scheduled-task and trial decisions.
//!
//! Split along its seams: the shared evidence-buffer parsing, journal query and
//! ordering, cloud merge/export admission, recovery and create-intent readback,
//! scheduled-task rules, trial phase checks, and hold/ownership release. Every
//! export and its ABI stays unchanged.

mod cloud;
mod evidence;
mod hold;
mod query;
mod recovery;
mod tasks;
mod trial;

#[cfg(test)]
mod tests;
