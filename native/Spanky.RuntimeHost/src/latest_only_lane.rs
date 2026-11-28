use std::io;
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::sync::{Arc, Condvar, Mutex, MutexGuard};
use std::thread::{self, JoinHandle};

use crate::cancel::CancellationToken;
use crate::logging;

/// A serial work lane that retains at most one pending item.
///
/// The action runs on one dedicated worker without holding the lane mutex.
/// Submissions replace an older pending value instead of accumulating a queue.
/// Errors and action panics are logged and do not terminate the worker.
pub struct LatestOnlyLane<T: Send + 'static> {
    shared: Arc<LaneShared<T>>,
    worker: Option<JoinHandle<()>>,
}

struct LaneShared<T> {
    state: Mutex<LaneState<T>>,
    ready: Condvar,
    cancellation: CancellationToken,
}

struct LaneState<T> {
    pending: Option<T>,
    closed: bool,
    complete_pending_on_dispose: bool,
}

impl<T: Send + 'static> LatestOnlyLane<T> {
    /// Creates a lane and starts its single worker.
    pub fn new<F>(action: F) -> io::Result<Self>
    where
        F: FnMut(T, CancellationToken) -> io::Result<()> + Send + 'static,
    {
        let shared = Arc::new(LaneShared {
            state: Mutex::new(LaneState {
                pending: None,
                closed: false,
                complete_pending_on_dispose: false,
            }),
            ready: Condvar::new(),
            cancellation: CancellationToken::new(),
        });
        let worker_shared = Arc::clone(&shared);
        let worker = thread::Builder::new()
            .name("SpankyLatestOnlyLane".to_string())
            .spawn(move || worker_loop(worker_shared, action))?;

        Ok(Self {
            shared,
            worker: Some(worker),
        })
    }

    /// Submits `value`, replacing any older pending value.
    ///
    /// Returns `false` after close or lifetime cancellation. The currently
    /// running action is never replaced or interrupted by a submission.
    pub fn submit(&self, value: T) -> bool {
        let previous = {
            let mut state = lock_state(&self.shared);
            if state.closed || self.shared.cancellation.is_cancelled() {
                return false;
            }
            let previous = state.pending.replace(value);
            self.shared.ready.notify_one();
            previous
        };
        // Dropping a caller-owned value may run arbitrary code, so it must not
        // happen while the lane mutex is held.
        drop(previous);
        true
    }

    /// Closes the lane to new submissions.
    ///
    /// With `complete_pending_on_dispose=true`, the worker finishes its active
    /// action and the latest pending item. With `false`, the pending item is
    /// discarded and the active action receives cancellation. The first close
    /// call fixes this policy; later calls are idempotent.
    ///
    /// This method only signals closure. Call [`Self::join`] or
    /// [`Self::shutdown`] before releasing resources that the action uses.
    pub fn close(&mut self, complete_pending_on_dispose: bool) {
        let previous = {
            let mut state = lock_state(&self.shared);
            if state.closed {
                return;
            }
            state.closed = true;
            state.complete_pending_on_dispose = complete_pending_on_dispose;
            if complete_pending_on_dispose {
                None
            } else {
                state.pending.take()
            }
        };

        if !complete_pending_on_dispose {
            self.shared.cancellation.cancel();
        }
        self.shared.ready.notify_all();
        drop(previous);
    }

    /// Waits for the worker to exit after closure.
    ///
    /// If the lane is still open, this uses the discard/cancel close policy.
    /// Repeated calls return `Ok(())`; a worker panic is reported as an I/O
    /// error. No mutex is held while joining.
    pub fn shutdown(&mut self) -> io::Result<()> {
        self.close(false);
        self.join()
    }

    /// Joins the worker without changing an already selected close policy.
    ///
    /// Call [`Self::close`] first to choose whether pending work is completed.
    /// Joining an open lane first closes it with the default discard/cancel
    /// policy.
    pub fn join(&mut self) -> io::Result<()> {
        self.close(false);
        let Some(worker) = self.worker.take() else {
            return Ok(());
        };
        worker
            .join()
            .map_err(|_| io::Error::other("LatestOnlyLane worker terminated with a panic"))
    }
}

impl<T: Send + 'static> Drop for LatestOnlyLane<T> {
    fn drop(&mut self) {
        self.close(false);
        if let Err(error) = self.join() {
            logging::error(
                "runtime-host",
                "LatestOnlyLane join failed during drop",
                Some(&error),
            );
        }
    }
}

fn worker_loop<T: Send + 'static>(
    shared: Arc<LaneShared<T>>,
    mut action: impl FnMut(T, CancellationToken) -> io::Result<()> + Send + 'static,
) {
    loop {
        let next = {
            let mut state = lock_state(&shared);
            loop {
                if shared.cancellation.is_cancelled()
                    || (state.closed
                        && (!state.complete_pending_on_dispose || state.pending.is_none()))
                {
                    let pending = state.pending.take();
                    drop(state);
                    drop(pending);
                    return;
                }
                if let Some(value) = state.pending.take() {
                    break value;
                }
                state = shared
                    .ready
                    .wait(state)
                    .unwrap_or_else(|poisoned| poisoned.into_inner());
            }
        };

        if shared.cancellation.is_cancelled() {
            return;
        }

        // The worker alone owns the action. The lane mutex is not held while
        // caller code runs, including its error paths and token checks.
        let result = catch_unwind(AssertUnwindSafe(|| {
            action(next, shared.cancellation.child())
        }));
        match result {
            Ok(Ok(())) => {}
            Ok(Err(error)) => log_action_error(&error),
            Err(payload) => {
                let detail = panic_detail(&payload);
                let _ = catch_unwind(AssertUnwindSafe(|| {
                    logging::error(
                        "runtime-host",
                        format!("LatestOnlyLane action panicked: {detail}"),
                        None,
                    );
                }));
            }
        }

        if shared.cancellation.is_cancelled() {
            let pending = lock_state(&shared).pending.take();
            drop(pending);
            return;
        }
    }
}

fn log_action_error(error: &io::Error) {
    let _ = catch_unwind(AssertUnwindSafe(|| {
        logging::error(
            "runtime-host",
            "LatestOnlyLane action failed; the next item will still be attempted",
            Some(error),
        );
    }));
}

fn panic_detail(payload: &(dyn std::any::Any + Send)) -> String {
    if let Some(message) = payload.downcast_ref::<&str>() {
        (*message).to_string()
    } else if let Some(message) = payload.downcast_ref::<String>() {
        message.clone()
    } else {
        "non-string panic payload".to_string()
    }
}

fn lock_state<T>(shared: &LaneShared<T>) -> MutexGuard<'_, LaneState<T>> {
    // No caller code or caller-owned value is dropped while this mutex is
    // held, so its bookkeeping remains consistent after a poisoned lock.
    shared
        .state
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner())
}
