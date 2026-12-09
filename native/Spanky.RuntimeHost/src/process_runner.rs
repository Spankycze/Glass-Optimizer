mod gate;
mod launch;
mod result;
mod spawn;
mod stream;
mod tools;

use std::time::Duration;

pub use launch::{
    run, run_streaming, run_with_environment, start_detached, start_detached_with_arguments,
    start_detached_with_options, DetachedOptions, ProcessRunner,
};
pub use result::ProcessResult;

pub(crate) use gate::*;
pub(crate) use result::*;
pub(crate) use spawn::*;
pub(crate) use stream::*;
pub(crate) use tools::*;

const MAX_STDOUT_BYTES: usize = 1024 * 1024;
const MAX_STDERR_BYTES: usize = 256 * 1024;
const POLL_INTERVAL: Duration = Duration::from_millis(10);
const QUEUE_CANCEL_POLL: Duration = Duration::from_millis(25);
const TERMINATION_TIMEOUT: Duration = Duration::from_secs(2);
const TASKKILL_TIMEOUT: Duration = Duration::from_secs(3);

const ERROR_BROKEN_PIPE: i32 = 109;
