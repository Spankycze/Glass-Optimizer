//! The power plan guard answers three questions about text it was handed.
//!
//! * Which registered Task Scheduler action belongs to this optimizer, so that
//!   deleting or replacing it is allowed at all. The scheduled task names are
//!   shared with anything else on the machine that writes a `cmd.exe` task, and
//!   a wrong answer here removes - or refuses to remove - a stranger's task.
//! * Which line of the guard's own status log proves a completed run. The guard
//!   appends forever; a half-written last record must never read as success.
//! * Whether a BCD setting the guard was asked to delete is still present in
//!   `bcdedit /enum {current}`. The delete already happened; a wrong answer
//!   reports a finished repair that left the platform clock override in place.
//!
//! None of the three launches a process: the caller already holds the XML
//! action values, the status line and the tool output. They are ported because
//! the answers are gates, and a gate is only worth having if one engine decides
//! it. The XML document itself stays with the managed reader, which prohibits
//! DTDs and bounds the document; the byte window over the status file stays
//! managed too, because shipping 16 KB across the boundary to find a newline
//! would move no rule.
//!
//! Every rule here mirrors the managed spelling it replaced, including where
//! the managed code trims: `.NET` trims the documented whitespace set, so the
//! table below is that set and not `[ \t]`.
//!
//! Split along its seams: `text` holds the unit constants and the matchers all
//! three questions share, and each question keeps its own module. Every gate
//! is re-exported here, so callers still name `power_guard::<gate>`.

mod exec;
mod legacy;
mod setting;
mod status;
mod text;

#[cfg(test)]
mod tests;

pub(crate) use exec::owned_exec_guid;
pub(crate) use legacy::legacy_cmd_owned_guid;
pub(crate) use setting::setting_line_present;
pub(crate) use status::status_line_is_successful;
pub(crate) use text::is_whitespace;
